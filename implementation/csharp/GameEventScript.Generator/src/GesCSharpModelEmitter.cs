// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// Writes C# 9 models for Unity: a sealed class per schema with value equality, settable properties in declared order, a
// constructor that sets every field and one that leaves every field at its zero value, an enum per closed Tag, an abstract
// class with one sealed subclass per alternative for a union, and the runtime's GesPoint and GesVector for spatial fields.
// Classes avoid struct copies that would share a list; no `record`, `init` accessor or Reflection is used.
internal static partial class GesCSharpModelEmitter
{
    // Members every model type declares or inherits.
    private static readonly string[] Reserved = ["Equals", "GetHashCode", "ToString", "GetType"];

    // The members that wire code adds to a packed root it declares itself.
    private static readonly string[] PackedWireMembers =
    [
        "BindingHash", "MaxByteCount", "Write", "ByteCount", "ToBytes", "Read", "WireEquals", "CopyFrom", "Quantize", "WriteDelta", "DeltaByteCount",
        "ToDeltaBytes", "ReadDelta", "ToValue", "ReadValue"
    ];

    internal static GesCodeDocument Emit(GesModelLayout layout, GesSchemaGenerateOptions options)
    {
        var schemaSet = GesSchemaSetReference.From(options);
        var topLevel = GesModelPlanner.TopLevel(layout, swift: false);
        schemaSet?.Reserve(topLevel);
        GesSchemaPlanner.CheckTopLevel(topLevel, swift: false);
        var access = options.Access == GesSchemaAccess.Public ? "public" : "internal";
        var space = GesSchemaPlanner.Namespace(options.Namespace, GesCSharpEmitter.Keywords);
        var prologue = new GesSchemaPlanner.Code();
        prologue.Blank();
        prologue.Line("#nullable enable");
        prologue.Blank();
        prologue.Line("using System;");
        prologue.Line("using System.Collections.Generic;");
        prologue.Line("using GameEventScript.Api;");
        // Model messages and sets convert to and from messages through the values class, which they need without --values.
        var messages = layout.Types.Exists(type => type.Kind != GesSchemaKind.Schema);
        // Projections convert from their sources through it too.
        var valued = options.Values || messages || layout.Types.Exists(type => type.Conversions.Count > 0);
        // Free data, handler sets and values whose type another field decides are types of that namespace.
        if (options.Bindings || valued || layout.Types.Exists(type => type.Open) || GesModelPlanner.UsesData(layout) || GesModelPlanner.UsesTypeValues(layout)) prologue.Line("using GameEventScript.Runtime.Values;");
        prologue.Blank();
        var header = GesModelPlanner.Header(layout);
        var suffix = GesSchemaPlanner.Suffix(header, options);
        var support = "__GesModels" + suffix;
        var values = "__GesModelValues" + suffix;
        var qualifier = "global::" + string.Concat(space.ConvertAll(part => part + "."));
        GesModelPlanner.CheckProtocols(layout, swift: false);
        if (options.Bindings || valued) GesModelPlanner.CheckDecoders(layout);
        var document = new GesCodeDocument { Header = header, Prologue = prologue.ToString(), Space = space };
        var computed = GesModelPlanner.Computed(layout, GesComputedEmitter.Helper(options.Namespace, suffix), swift: false);
        // The callee that reads a document and the schema set that prints one: the schema set's, or those of the helper holding
        // the sources of this file.
        // The helper that checks a schema set given to the readers of models that reach an open schema.
        var given = "__GesModelSets" + suffix;
        (string Read, string Set, string Given)? documents = !options.Documents ? null
            : schemaSet is not null ? (schemaSet.Qualified + ".ReadDocument", schemaSet.Qualified + ".Set", given)
            : ("__GesModelDocuments" + suffix + ".Read", "__GesModelDocuments" + suffix + ".Set", given);
        var documentType = options.Documents ? GesModelPlanner.DocumentType(layout, space) : "";
        // The document type holds a class per root with a property Value beside its static FromDocument, which a C# class of
        // either name cannot hold.
        foreach (var root in layout.Roots)
            if (options.Documents && root is "Value" or "FromDocument")
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The document type '{documentType}' declares the class '{root}' for that root, which C# cannot hold beside its member {root}.");
        var schemas = "__GesModelSchemas" + suffix;
        // Bindings and documents concern the schemas only.
        var plain = Schemas(layout);
        // What another generation declares for this one, it references in that generation's namespace instead.
        foreach (var type in layout.Types.FindAll(type => !type.Shared))
            document.Units.Add(new GesCodeUnit(type.Name, code =>
            {
                if (type.Kind == GesSchemaKind.Messages) MessageSet(code, layout, type, access, support, qualifier, values, schemas);
                else if (type.Kind == GesSchemaKind.Message) Record(code, layout, type, access, support, qualifier, false, null, computed, null, values, schemas);
                else Record(code, layout, type, access, support, qualifier, options.Bindings, valued ? values : null, computed, plain.Roots.Contains(type.Name) ? documents : null);
            }));
        foreach (var protocol in layout.Protocols.FindAll(protocol => !protocol.Shared)) document.Units.Add(new GesCodeUnit(protocol.Name, code => Interface(code, layout, protocol, access)));
        // Ids of several values convert through the handle types of the schema set, or of the embedded sources.
        var idTypes = schemaSet is not null ? schemaSet.Qualified + ".Set" : IdTypesHolder(suffix) + ".Set";
        var declaredHandles = layout.Handles.FindAll(handle => !handle.Shared);
        foreach (var handle in declaredHandles)
            document.Units.Add(new GesCodeUnit(GesModelPlanner.HandleName(handle.Name), code => Handle(code, layout.Handles, handle, access, idTypes), handle: handle.Name));
        if (schemaSet is null && HoldsIdValues(declaredHandles))
            document.Units.Add(new GesCodeUnit("", code => IdTypes(code, IdTypesHolder(suffix), layout.Sources, layout.Builtin, options.Split != GesSchemaSplit.None)));
        foreach (var (name, tags) in GesModelPlanner.TagSets(layout).FindAll(set => !layout.SharedTagSets.Contains(set.Name)))
            document.Units.Add(new GesCodeUnit(name, code => TagEnum(code, name, tags, access, $"/// <summary>The tag set <c>:{name}</c>, in declared order.</summary>")));
        foreach (var union in GesModelPlanner.Unions(layout).FindAll(union => !layout.SharedUnions.Contains(union.Union)))
            document.Units.Add(new GesCodeUnit(union.Union, code =>
            {
                // The nested types of the alternatives lie within the union's class, beside its alternatives.
                var names = new List<(string, string)>();
                foreach (var reserved in Reserved) names.Add((reserved, "the inherited member " + reserved));
                foreach (var alternative in union.Alternatives) names.Add((alternative.Label, "the alternative " + alternative.Label));
                names.AddRange(GesModelPlanner.UnionTypes(union));
                GesSchemaPlanner.Unique(union.Union, names, topLevel);
                Declarations(code, union, support, qualifier, union.Union, access);
            }));
        var stores = options.Stores ? GesModelPlanner.Stores(layout, topLevel) : [];
        var storeSet = schemaSet is not null ? schemaSet.Qualified + ".Set" : "__GesModelDocuments" + suffix + ".Set";
        foreach (var store in stores) document.Units.Add(new GesCodeUnit(store.Name, code => Store(code, store, access, qualifier, storeSet, given), handle: store.Handle.Name));
        if (options.Bindings) document.Units.Add(new GesCodeUnit("", code => Bindings(code, plain, access, qualifier, support, computed)));
        if (valued) document.Units.Add(new GesCodeUnit("", code => Values(code, layout, values, qualifier, support, computed)));
        if (messages) document.Units.Add(new GesCodeUnit("", code => SchemasHolder(code, layout, schemas, schemaSet)));
        if (documents is not null && plain.Roots.Count > 0)
        {
            document.Units.Add(new GesCodeUnit("", code => DocumentType(code, plain, documentType, documents.Value, access, qualifier)));
            if (schemaSet is null) document.Units.Add(new GesCodeUnit("", code => DocumentsHolder(code, layout, "__GesModelDocuments" + suffix)));
        }

        // A store's state is a model root, so the stores add no reason of their own.
        if (documents is not null && plain.Roots.Exists(root => GesModelPlanner.ReachesOpen(layout, root)))
            document.Units.Add(new GesCodeUnit("", code => GivenSets(code, given, stores.Exists(store => store.Open))));

        if (schemaSet?.Declared is { } setName)
            document.Units.Add(new GesCodeUnit("", code => GesSchemaSetReference.WriteCSharp(code, setName, access, layout.Sources, layout.Builtin, [], networks: false)));
        var geometry = GesModelPlanner.UsesGeometry(layout);
        var data = GesModelPlanner.UsesData(layout);
        var handleMaps = GesModelPlanner.UsesHandleMaps(layout);
        var typeValues = GesModelPlanner.UsesTypeValues(layout);
        document.Units.Add(new GesCodeUnit("", code => Support(code, support, options.Bindings || valued, geometry, data, layout.Types.Exists(type => type.Open), handleMaps, typeValues, GesModelPlanner.UsesFailures(layout), GesModelPlanner.ClosedTags(layout), qualifier)));
        if (layout.Types.Exists(type => type.Derived.Length > 0))
            document.Units.Add(new GesCodeUnit("", code => GesComputedLibrary.Write(
                code,
                computed.HelperName,
                swift: false,
                options.Bindings || valued || computed.NeedsValues(layout.Types.ConvertAll(type => (type.Name, type.Derived))),
                GesComputedEmitter.UsesMath(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesSpatial(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesIntegers(layout.Types.ConvertAll(type => type.Derived)),
                GesComputedEmitter.UsesTemporal(layout.Types.ConvertAll(type => type.Derived)))));
        return document;
    }

    // Reads a document of any root by its header, so that a host reading files of several kinds needs no switch on names.
    private static void DocumentType(GesSchemaPlanner.Code code, GesModelLayout layout, string name, (string Read, string Set, string Given) documents, string access, string qualifier)
    {
        var open = layout.Roots.Exists(root => GesModelPlanner.ReachesOpen(layout, root));
        code.Line($"/// <summary>A GES document of one of the model roots of this file, chosen by its header <c>:Schema(:Name)</c>.</summary>");
        code.Line($"{access} abstract class {name}");
        code.Open("{");
        code.Line($"private {name}()");
        code.Open("{");
        code.Close();
        foreach (var root in layout.Roots)
        {
            code.Blank();
            code.Line($"/// <summary>A document of <c>:{root}</c>.</summary>");
            code.Line($"public sealed class {root} : {name}");
            code.Open("{");
            code.Line("/// <summary>Holds a record.</summary>");
            code.Line("/// <param name=\"value\">The record.</param>");
            code.Line($"public {root}({qualifier}{root} value)");
            code.Open("{");
            code.Line("Value = value;");
            code.Close();
            code.Blank();
            code.Line("/// <summary>Gets the record.</summary>");
            code.Line($"public {qualifier}{root} Value {{ get; }}");
            code.Close();
        }

        code.Blank();
        code.Line("/// <summary>Reads GES document text whose header names a model root of this file, as that root's <c>FromDocument</c> does.</summary>");
        code.Line("/// <param name=\"text\">The document text.</param>");
        if (open) code.Line(SchemasParameter);
        code.Line("/// <returns>The document of the root its header names.</returns>");
        code.Line("/// <exception cref=\"GesDocumentException\">The text is no document, names no root of this file (<c>document.schemaMismatch</c>), or");
        code.Line("/// breaks its schema, with the <c>document.*</c> or <c>wire.*</c> code, the line, the column and the field path.</exception>");
        if (open) code.Line("/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares a root of this file differently than this file.</exception>");
        code.Line($"public static {name} FromDocument(string text{(open ? ", GesSchemaSet? schemas = null" : "")})");
        code.Open("{");
        var expected = string.Concat(layout.Roots.ConvertAll(root => ", " + GesSchemaPlanner.Literal(root, false)));
        if (open)
        {
            code.Line("if (schemas is not null)");
            code.Open("{");
            foreach (var root in layout.Roots) code.Line($"{documents.Given}.Check(schemas, {GesSchemaPlanner.Literal(layout.Type(root).Lookup, false)}, {qualifier}{root}.SchemaHash);");
            code.Close();
            code.Blank();
            code.Line($"var document = schemas is null ? {documents.Read}(text{expected}) : GesSchemaDocument.Read(schemas, text{expected});");
        }
        else code.Line($"var document = {documents.Read}(text{expected});");
        code.Line("try");
        code.Open("{");
        code.Line("switch (document.Schema)");
        code.Open("{");
        for (var index = 0; index < layout.Roots.Count; index++)
        {
            var root = layout.Roots[index];
            code.Line(index + 1 < layout.Roots.Count ? $"case {GesSchemaPlanner.Literal(root, false)}:" : "default:");
            code.Line($"    return new {root}({qualifier}{root}.FromGesValue(document.Value));");
        }

        code.Close();
        code.Close();
        code.Line("catch (GesWireException error)");
        code.Open("{");
        code.Line("throw document.Locate(error);");
        code.Close();
        code.Close();
        code.Close();
    }

    // The documentation of the parameter that takes another schema set than the embedded one.
    private const string SchemasParameter = "/// <param name=\"schemas\">The schema set to check against, such as one that <see cref=\"GesSchemaSet.Extend\"/> builds to add fields; the schema sources of this file when null.</param>";

    // The checks of a schema set that a caller gives to a reader or writer: it must declare the model's schema, or the store's
    // handle type, as this file does, apart from the fields it adds, which no hash holds.
    private static void GivenSets(GesSchemaPlanner.Code code, string name, bool stores)
    {
        code.Line("/// <summary>Checks a schema set given in place of the schema sources of this file: only the fields it adds to open schemas may differ.</summary>");
        code.Line($"internal static class {name}");
        code.Open("{");
        code.Line("internal static GesSchemaSet Check(GesSchemaSet schemas, string name, ulong hash)");
        code.Open("{");
        code.Line("try");
        code.Open("{");
        code.Line("if (schemas.Schema(name).Hash == hash) return schemas;");
        code.Close();
        code.Line("catch (GesSchemaException)");
        code.Open("{");
        code.Line("// The set declares no schema of that name.");
        code.Close();
        code.Blank();
        code.Line("throw new global::System.ArgumentException(\"The schema set does not declare :\" + name + \" as this generated code does; build it on the set of the generated code.\", nameof(schemas));");
        code.Close();
        if (stores)
        {
            code.Blank();
            code.Line("internal static GesHandleType HandleType(GesSchemaSet schemas, string name, GesHandleType own)");
            code.Open("{");
            code.Line("try");
            code.Open("{");
            code.Line("var type = schemas.HandleType(name);");
            code.Line("if (type.LinkHash == own.LinkHash) return type;");
            code.Close();
            code.Line("catch (GesSchemaException)");
            code.Open("{");
            code.Line("// The set declares no handle type of that name.");
            code.Close();
            code.Blank();
            code.Line("throw new global::System.ArgumentException(\"The schema set does not declare @\" + name + \" as this generated code does; build it on the set of the generated code.\", nameof(schemas));");
            code.Close();
        }

        code.Close();
    }

    // The schema sources of this file, parsed when a document is first read.
    // With stores it also offers the parsed set, which they look their handle types up in.
    private static void DocumentsHolder(GesSchemaPlanner.Code code, GesModelLayout layout, string holder)
    {
        code.Line("/// <summary>The schema sources of this file, against which documents are read and printed.</summary>");
        code.Line($"internal static class {holder}");
        code.Open("{");
        code.Line("private static GesSchemaSet? __set;");
        code.Blank();
        code.Line("internal static GesSchemaDocument Read(string text, params string[] roots) => GesSchemaDocument.Read(Set, text, roots);");
        code.Blank();
        code.Line($"internal static GesSchemaSet Set => {GesSchemaPlanner.ParseOnce(layout.Builtin)}");
        code.Indent();
        for (var index = 0; index < layout.Sources.Count; index++)
        {
            var source = layout.Sources[index];
            code.Line($"new GesSchemaSource({GesSchemaPlanner.Literal(source.Name, false)}, string.Join(\"\\n\", new[]");
            code.Open("{");
            foreach (var line in source.Text.Split('\n')) code.Line(GesSchemaPlanner.Literal(line, false) + ",");
            code.Close(index + 1 < layout.Sources.Count ? "}))," : GesSchemaPlanner.ParseOnceEnd);
        }

        code.Dedent();
        code.Close();
    }

    private static string Parameter(string pascal)
    {
        var name = GesSchemaPlanner.Camel(pascal);
        return GesCSharpEmitter.Keywords.Contains(name) ? "@" + name : name;
    }

    // The read-only properties of the fields a schema lends with `with`.
    private static void Interface(GesSchemaPlanner.Code code, GesModelLayout layout, GesModelProtocol protocol, string access)
    {
        var refines = protocol.Takes.ConvertAll(name => GesModelPlanner.ProtocolReference(layout, name, swift: false));
        code.Line($"/// <summary>The fields of the schema <c>:{protocol.Name}</c>, which every model type that takes them unchanged with <c>with</c> has.</summary>");
        code.Line($"{access} interface {GesModelPlanner.ProtocolName(layout, protocol.Name, swift: false)}{(refines.Count > 0 ? " : " + string.Join(", ", refines) : "")}");
        code.Open("{");
        var first = true;
        foreach (var field in GesModelPlanner.Fields(new GesModelType { Name = protocol.Name, Fields = protocol.Fields }))
        {
            if (!first) code.Blank();
            first = false;
            code.Line($"/// <summary><c>{Escape(field.Field.Name + ": " + GesModelPlanner.Describe(layout, field.Field))}</c></summary>");
            code.Line($"{Type(field.Value)} {field.Base} {{ get; }}");
        }

        code.Close();
    }

    private static void Record(
        GesSchemaPlanner.Code code,
        GesModelLayout layout,
        GesModelType type,
        string access,
        string support,
        string qualifier,
        bool bindings,
        string? values,
        GesComputedEmitter computed,
        (string Read, string Set, string Given)? documents,
        string? messageValues = null,
        string? schemas = null)
    {
        if (type.Packed is not null)
        {
            PackedRecord(code, layout, type, access, support, qualifier, bindings, values, computed, documents);
            return;
        }

        var fields = GesModelPlanner.Fields(type);
        // A C# member cannot take the name of its type.
        var names = new List<(string, string)> { (type.Name, "the type itself") };
        foreach (var reserved in Reserved) names.Add((reserved, "the inherited member " + reserved));
        names.Add(("SchemaHash", "the generated member SchemaHash"));
        if (bindings)
            foreach (var reserved in new[] { "ToExternalValue", "FromExternalValue" }) names.Add((reserved, "the generated member " + reserved));
        if (values is not null)
            foreach (var reserved in new[] { "ToGesValue", "ToStoredValue", "FromGesValue", "SchemaName", "ModelReader" }) names.Add((reserved, "the generated member " + reserved));
        if (documents is not null)
            foreach (var reserved in new[] { "FromDocument", "ToDocument" }) names.Add((reserved, "the generated member " + reserved));
        if (values is not null && type.Conversions.Count > 0) names.Add(("From", "the generated member From"));
        if (messageValues is not null)
            foreach (var reserved in new[] { MessageMembers, MessageIdentityMembers })
                foreach (var name in reserved) names.Add((name, "the generated member " + name));
        if (bindings && fields.Exists(field => field.Field.Name == "fields"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{type.Name}', the field fields and the generated field fields of its bindings share a name.");
        // The values of the record defaults are held by a class named after the type.
        if ((bindings || values is not null) && fields.Exists(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record }) && GesModelPlanner.TopLevel(layout, swift: false).Contains(type.Name + "Defaults"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The record defaults of '{type.Name}' are generated as '{type.Name}Defaults', which hides the top-level type of that name.");
        foreach (var field in fields)
        {
            names.Add((field.Base, "the field " + field.Field.Name));
            Nested(field.Value, names, field.Field.Name);
        }

        if (type.Open) names.Add(("AddedFields", "the generated member AddedFields"));
        foreach (var constant in type.Constants) names.Add((GesSchemaPlanner.Pascal(constant.Name), "the let " + constant.Name));
        GesComputedEmitter.Names(type.Derived, type.Name, swift: false, names);
        GesSchemaPlanner.Unique(type.Name, names, GesModelPlanner.TopLevel(layout, swift: false));

        code.Line(type.Kind == GesSchemaKind.Message
            ? $"/// <summary>The model of the message <c>{type.Declared}</c>: its arguments and a Boolean per tag, a plain value that is never encoded and compares by value.</summary>"
            : $"/// <summary>The model of the schema <c>:{type.Name}</c>: a plain value that is never encoded and compares by value.</summary>");
        code.Line($"{access} sealed class {type.Name} : IEquatable<{type.Name}>{string.Concat(GesModelPlanner.Adopted(layout, type, swift: false).ConvertAll(name => ", " + name))}{(type.Kind == GesSchemaKind.Message ? ", IGesMessageModel" : values is not null ? ", IGesModel" : "")}");
        code.Open("{");
        code.Line(type.Kind == GesSchemaKind.Message
            ? $"/// <summary>The hash of the message <c>{type.Declared}</c>, which wire code of it carries too; a test that compares it notices stale generated code.</summary>"
            : $"/// <summary>The hash of the schema <c>:{type.Name}</c>, which wire records of it carry too; a test that compares it notices stale generated code.</summary>");
        code.Line($"public const ulong SchemaHash = 0x{GesSchemaLayoutJson.Hex(type.Hash)}UL;");
        if (type.Kind == GesSchemaKind.Message) MessageIdentity(code, type);
        else if (values is not null) ModelIdentity(code, type.Name);
        GesCSharpEmitter.Lets(code, type.Constants);
        code.Blank();
        // An open schema's added fields are one more member, a free Map after the declared fields.
        var members = GesModelPlanner.Members(type, fields);
        var order = GesModelPlanner.ReadOrder(members);
        code.Line("/// <summary>Creates a record with every field at its default or zero value: absent, empty or the first alternative.</summary>");
        code.Line($"public {type.Name}()");
        code.Open("{");
        foreach (var index in order)
            if (GesModelPlanner.Sibling(members, members[index]) is { } named) code.Line($"{members[index].Base} = {members[named].Base};");
            else if (Allocating(layout, members[index]) is { } created) code.Line($"{members[index].Base} = {created};");
        code.Close();
        if (members.Count > 0)
        {
            code.Blank();
            code.Line("/// <summary>Creates a record from its fields.</summary>");
            var (documentation, parameters, assignments) = Constructor(layout, members, order, type.Kind != GesSchemaKind.Schema);
            if (type.Open) documentation[^1] = "/// <param name=\"addedFields\">The fields that the schema of this file does not declare; none by default.</param>";
            foreach (var line in documentation) code.Line(line);
            code.Line($"public {type.Name}({string.Join(", ", parameters)})");
            code.Open("{");
            foreach (var line in assignments) code.Line(line);
            code.Close();
        }

        foreach (var field in fields)
        {
            code.Blank();
            code.Line($"/// <summary><c>{Escape(field.Field.Name + ": " + GesModelPlanner.Describe(layout, field.Field))}</c></summary>");
            // Both constructors assign a sibling default and a created object, so neither needs an initializer.
            // Free data starts as its empty default value.
            var initial = Allocating(layout, field) is not null || GesModelPlanner.Sibling(fields, field) is not null || IsData(field.Value)
                ? ""
                : field.Field.Default is { Kind: not GesSchemaDefaultKind.Field } fallback ? Native(layout, field.Value, fallback) : Initial(field.Value);
            code.Line($"public {Type(field.Value)} {field.Base} {{ get; set; }}{(initial.Length > 0 ? " = " + initial + ";" : "")}");
        }

        if (type.Open)
        {
            code.Blank();
            code.Line("/// <summary>Gets or sets the fields that the schema of this file does not declare, by name: those that <c>extend schema</c> adds in the schema set a");
            code.Line("/// value was read with. A record is a normalized Record of its schema. Writing puts them back; the name of a declared field throws there.</summary>");
            code.Line("public GesDataMap AddedFields { get; set; }");
        }

        computed.Members(code, type.Name, type.Derived, "public");

        code.Blank();
        code.Line("/// <summary>Compares every field by value.</summary>");
        code.Line("/// <param name=\"other\">The other record.</param>");
        code.Line("/// <returns>Whether both hold equal values.</returns>");
        code.Line($"public bool Equals({type.Name}? other)");
        code.Open("{");
        code.Line("if (other is null) return false;");
        code.Line("if (ReferenceEquals(this, other)) return true;");
        if (members.Count == 0) code.Line("return true;");
        for (var index = 0; index < members.Count; index++)
        {
            var test = Equal(members[index].Value, members[index].Base, "other." + members[index].Base, support);
            var end = index == members.Count - 1 ? ";" : "";
            code.Line(index == 0 ? "return " + test + end : "    && " + test + end);
        }
        code.Close();
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line($"public override bool Equals(object? obj) => obj is {type.Name} other && Equals(other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public override int GetHashCode()");
        code.Open("{");
        code.Line("unchecked");
        code.Open("{");
        code.Line("var hash = 17;");
        foreach (var field in members) code.Line($"hash = (hash * 31) + {Hash(field.Value, field.Base, support)};");
        code.Line("return hash;");
        code.Close();
        code.Close();
        code.Blank();
        Operators(code, type.Name, "record");
        if (bindings)
        {
            code.Blank();
            code.Line($"/// <summary>Wraps the record as the external value <c>:{type.Name}</c> of <see cref=\"GesTypes\"/>; scripts read its fields when they read them.</summary>");
            code.Line("/// <returns>The GES value.</returns>");
            code.Line($"public GesValue ToExternalValue() => GesValue.GesExternal(new GesTypes.{type.Name}__Value(this));");
            code.Blank();
            code.Line($"/// <summary>Reads a <c>:{type.Name}</c> that a script holds.</summary>");
            code.Line("/// <param name=\"value\">The value.</param>");
            code.Line("/// <returns>The record, or null for another value.</returns>");
            code.Line($"public static {type.Name}? FromExternalValue(in GesValue value) => value.ExternalValue is GesTypes.{type.Name}__Value held ? held.Record : null;");
        }

        if (values is not null)
        {
            code.Blank();
            code.Line("/// <summary>Converts the record into a plain GES Record of its fields, as <see cref=\"GesSchemaValues\"/> decodes the bytes of the record:");
            code.Line("/// a lazy Record over a snapshot of the record taken now, which later changes of the record do not change.</summary>");
            code.Line("/// <returns>The Record, with the computed fields at every depth.</returns>");
            code.Line($"public GesValue ToGesValue() => {values}.LazyValue(this);");
            code.Blank();
            StoredValue(code, values);
            code.Blank();
            code.Line("/// <summary>Reads a Record of this schema, or a Map of only its fields, as <see cref=\"GesSchemaValues\"/> encodes it.</summary>");
            code.Line("/// <param name=\"value\">The value.</param>");
            code.Line("/// <returns>The record.</returns>");
            code.Line("/// <exception cref=\"GesWireException\">A field does not convert: <c>wire.typeMismatch</c> at its path.</exception>");
            code.Line($"public static {type.Name} FromGesValue(GesValue value) => {values}.Read{type.Name}(value, \"\");");
            foreach (var conversion in type.Conversions)
            {
                var packed = layout.Type(conversion.Source).Packed is not null;
                code.Blank();
                code.Line($"/// <summary>Narrows a <c>:{conversion.Source}</c> to this projection: every taken field along its path, absent where an optional Record");
                code.Line("/// on the path is absent. It never fails, since the source holds valid values.</summary>");
                code.Line("/// <param name=\"source\">The value to narrow.</param>");
                code.Line("/// <returns>The projected value.</returns>");
                if (!packed) code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"source\"/> is null.</exception>");
                code.Line($"public static {type.Name} From({layout.Type(conversion.Source).Space ?? qualifier}{conversion.Source} source) => {values}.{type.Name}__From__{conversion.Source}({(packed ? "source" : "source ?? throw new global::System.ArgumentNullException(nameof(source))")});");
            }
        }

        if (documents is not null)
        {
            code.Blank();
            code.Line($"/// <summary>Reads a record from GES document text with the header <c>:Schema(:{type.Name})</c>: the document is checked against");
            code.Line("/// the schema sources of this file, and fields it leaves out take their defaults. Reading allocates and does no file I/O.</summary>");
            code.Line("/// <param name=\"text\">The document text.</param>");
            var open = GesModelPlanner.ReachesOpen(layout, type.Name);
            var root = GesSchemaPlanner.Literal(type.Declared, false);
            if (open) code.Line(SchemasParameter);
            code.Line("/// <returns>The record.</returns>");
            code.Line("/// <exception cref=\"GesDocumentException\">The text is no document, names another schema (<c>document.schemaMismatch</c>), or breaks");
            code.Line("/// the schema, with the <c>document.*</c> or <c>wire.*</c> code, the line, the column and the field path.</exception>");
            if (open) code.Line($"/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares <c>:{type.Name}</c> differently than this file.</exception>");
            code.Line($"public static {type.Name} FromDocument(string text{(open ? ", GesSchemaSet? schemas = null" : "")})");
            code.Open("{");
            code.Line(open
                ? $"var document = schemas is null ? {documents.Value.Read}(text, {root}) : GesSchemaDocument.Read({Given(type, documents.Value.Given)}, text, {root});"
                : $"var document = {documents.Value.Read}(text, {root});");
            code.Line("try");
            code.Open("{");
            code.Line("return FromGesValue(document.Value);");
            code.Close();
            code.Line("catch (GesWireException error)");
            code.Open("{");
            code.Line("throw document.Locate(error);");
            code.Close();
            code.Close();
            ToDocument(code, type, open ? $"schemas is null ? {documents.Value.Set} : {Given(type, documents.Value.Given)}" : documents.Value.Set, open);
        }

        if (messageValues is not null) MessageConversions(code, type, messageValues, schemas!);
        foreach (var field in fields) Declarations(code, field.Value, support, qualifier);
        code.Close();
    }

    // A packed type that wire code declares itself, without conversions, as the model code of the same schema declares it.
    internal static void PackedType(GesSchemaPlanner.Code code, GesModelLayout layout, string name, string access, string qualifier, Action<GesSchemaPlanner.Code>? wire)
    {
        var type = layout.Types.Find(candidate => candidate.Name == name)!;
        PackedRecord(code, layout, type, access, "", qualifier, false, null, GesModelPlanner.Computed(layout, "", swift: false), null, wire);
    }

    // A packed schema's model: a struct over one word whose fields are properties at their bits, so that a list of them is a
    // dense array of words; wire code of the same schema holds the same word. Equality and hashing compare the word.
    private static void PackedRecord(
        GesSchemaPlanner.Code code,
        GesModelLayout layout,
        GesModelType type,
        string access,
        string support,
        string qualifier,
        bool bindings,
        string? values,
        GesComputedEmitter computed,
        (string Read, string Set, string Given)? documents,
        Action<GesSchemaPlanner.Code>? members = null)
    {
        var fields = GesModelPlanner.Fields(type);
        var wire = type.Packed!.Type(type.Name);
        var raw = GesCSharpEmitter.PackedRaw(wire.PackedWidth);
        var names = new List<(string, string)> { (type.Name, "the type itself") };
        foreach (var reserved in Reserved) names.Add((reserved, "the inherited member " + reserved));
        foreach (var reserved in new[] { "SchemaHash", "Bits", "RawValue", "IsValid", "FromRaw", "FromRawUnchecked" }) names.Add((reserved, "the generated member " + reserved));
        // A packed wire root that the wire code declares itself also holds the wire members.
        if (members is not null)
            foreach (var reserved in PackedWireMembers) names.Add((reserved, "the wire member " + reserved));
        if (bindings)
            foreach (var reserved in new[] { "ToExternalValue", "FromExternalValue" }) names.Add((reserved, "the generated member " + reserved));
        if (values is not null)
            foreach (var reserved in new[] { "ToGesValue", "ToStoredValue", "FromGesValue", "SchemaName", "ModelReader" }) names.Add((reserved, "the generated member " + reserved));
        if (documents is not null)
            foreach (var reserved in new[] { "FromDocument", "ToDocument" }) names.Add((reserved, "the generated member " + reserved));
        if (bindings && fields.Exists(field => field.Field.Name == "fields"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{type.Name}', the field fields and the generated field fields of its bindings share a name.");
        if ((bindings || values is not null) && fields.Exists(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record }) && GesModelPlanner.TopLevel(layout, swift: false).Contains(type.Name + "Defaults"))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The record defaults of '{type.Name}' are generated as '{type.Name}Defaults', which hides the top-level type of that name.");
        foreach (var field in fields)
        {
            names.Add((field.Base, "the field " + field.Field.Name));
            names.Add(("With" + field.Base, "the generated member With" + field.Base));
            Nested(field.Value, names, field.Field.Name);
        }

        foreach (var constant in type.Constants) names.Add((GesSchemaPlanner.Pascal(constant.Name), "the let " + constant.Name));
        GesComputedEmitter.Names(type.Computed, type.Name, swift: false, names);
        GesSchemaPlanner.Unique(type.Name, names, GesModelPlanner.TopLevel(layout, swift: false));

        var packed = new List<GesCSharpEmitter.PackedField>();
        var bits = GesCSharpEmitter.PackedLayout(type.Packed, wire);
        for (var index = 0; index < fields.Count; index++)
        {
            var value = fields[index].Value;
            var nestedRaw = value.Kind == GesModelKind.Schema ? GesCSharpEmitter.PackedRaw(type.Packed.Type(value.Model.Schema).PackedWidth) : null;
            packed.Add(new GesCSharpEmitter.PackedField(bits[index].Field, bits[index].Shift, bits[index].Width, fields[index].Base, Plain(value, qualifier), nestedRaw));
        }

        var width = wire.PackedWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
        code.Line($"/// <summary>The model of the packed schema <c>:{type.Name}</c>: one {width}-bit word, whose fields lie at their bits from the least");
        code.Line($"/// significant bit in declared order, as the record's wire bytes hold them. <c>default</c> is the word 0, not the defaults.</summary>");
        code.Line($"{access} struct {type.Name} : IEquatable<{type.Name}>{string.Concat(GesModelPlanner.Adopted(layout, type, swift: false).ConvertAll(name => ", " + name))}{(values is not null && type.Kind != GesSchemaKind.Message ? ", IGesModel" : "")}");
        code.Open("{");
        code.Line($"/// <summary>The hash of the schema <c>:{type.Name}</c>, which wire records of it carry too; a test that compares it notices stale generated code.</summary>");
        code.Line($"public const ulong SchemaHash = 0x{GesSchemaLayoutJson.Hex(type.Hash)}UL;");
        if (values is not null && type.Kind != GesSchemaKind.Message) ModelIdentity(code, type.Name);
        code.Blank();
        code.Line("/// <summary>The bits that the fields take, those of the record on the wire; the word's other bits are zero.</summary>");
        code.Line($"public const int Bits = {wire.PackedBits.ToString(System.Globalization.CultureInfo.InvariantCulture)};");
        GesCSharpEmitter.Lets(code, type.Constants);
        code.Blank();
        code.Line($"private {raw} _raw;");
        code.Blank();
        code.Line($"private {type.Name}({raw} raw) => _raw = raw;");
        if (fields.Count > 0)
        {
            var trailing = fields.Count;
            while (trailing > 0 && fields[trailing - 1].Field.Default is not null) trailing--;
            code.Blank();
            code.Line("/// <summary>Creates a record from its fields.</summary>");
            foreach (var field in fields)
            {
                var note = GesModelPlanner.Sibling(fields, field) is { } named ? $"; null takes <c>{fields[named].Field.Name}</c>" : "";
                code.Line($"/// <param name=\"{GesSchemaPlanner.Camel(field.Base)}\">The field <c>{field.Field.Name}</c>{note}.</param>");
            }

            code.Line("/// <exception cref=\"ArgumentOutOfRangeException\">A value lies outside its field.</exception>");
            var parameters = new List<string>();
            for (var index = 0; index < fields.Count; index++)
            {
                var field = fields[index];
                var optional = index >= trailing;
                parameters.Add(GesModelPlanner.Sibling(fields, field) is null
                    ? $"{Type(field.Value)} {Parameter(field.Base)}{(optional ? " = " + Native(layout, field.Value, field.Field.Default!) : "")}"
                    : $"{Plain(field.Value)}? {Parameter(field.Base)}{(optional ? " = null" : "")}");
            }

            code.Line($"public {type.Name}({string.Join(", ", parameters)})");
            code.Open("{");
            code.Line("_raw = 0;");
            foreach (var index in GesModelPlanner.ReadOrder(fields))
            {
                var field = fields[index];
                var fallback = GesModelPlanner.Sibling(fields, field) is { } named ? " ?? " + fields[named].Base : "";
                code.Line($"{field.Base} = {Parameter(field.Base)}{fallback};");
            }

            code.Close();
        }

        code.Blank();
        code.Line("/// <summary>Gets the word, whose first <see cref=\"Bits\"/> bits, written little-endian, are the record's wire bytes.</summary>");
        code.Line($"public readonly {raw} RawValue => _raw;");
        code.Blank();
        code.Line("/// <summary>Tests whether a word holds a valid value in every field: an index within its range or tag set and zero bits");
        code.Line("/// above <see cref=\"Bits\"/>.</summary>");
        code.Line("/// <param name=\"raw\">The word.</param>");
        code.Line("/// <returns>Whether the word is a record of this schema.</returns>");
        var checks = GesCSharpEmitter.PackedChecks(packed);
        if (wire.PackedBits < wire.PackedWidth) checks.Insert(0, $"((ulong)raw >> {wire.PackedBits.ToString(System.Globalization.CultureInfo.InvariantCulture)}) == 0");
        code.Line($"public static bool IsValid({raw} raw) => {(checks.Count == 0 ? "true" : string.Join(" && ", checks))};");
        code.Blank();
        code.Line("/// <summary>Reads a word from foreign data, checked as decoding checks it.</summary>");
        code.Line("/// <param name=\"raw\">The word.</param>");
        code.Line("/// <returns>The record, or null when the word is not valid.</returns>");
        code.Line($"public static {type.Name}? FromRaw({raw} raw) => IsValid(raw) ? new {type.Name}(raw) : null;");
        code.Blank();
        code.Line("/// <summary>Takes a word whose validity is known, without checking it; an invalid word gives values outside their fields.</summary>");
        code.Line("/// <param name=\"raw\">The word.</param>");
        code.Line("/// <returns>The record.</returns>");
        code.Line($"public static {type.Name} FromRawUnchecked({raw} raw) => new {type.Name}(raw);");
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            code.Blank();
            code.Line($"/// <summary><c>{Escape(field.Field.Name + ": " + GesModelPlanner.Describe(layout, field.Field))}</c></summary>");
            code.Line($"/// <exception cref=\"ArgumentOutOfRangeException\">A value set lies outside the field.</exception>");
            code.Line($"public {Type(field.Value)} {field.Base}");
            code.Open("{");
            GesCSharpEmitter.PackedAccessors(code, packed[index], raw);
            code.Close();
            code.Blank();
            code.Line($"/// <summary>Copies the record with another <c>{field.Field.Name}</c>.</summary>");
            code.Line("/// <param name=\"value\">The value.</param>");
            code.Line("/// <returns>The copy.</returns>");
            code.Line("/// <exception cref=\"ArgumentOutOfRangeException\">The value lies outside the field.</exception>");
            code.Line($"public {type.Name} With{field.Base}({Type(field.Value)} value)");
            code.Open("{");
            code.Line("var copy = this;");
            code.Line($"copy.{field.Base} = value;");
            code.Line("return copy;");
            code.Close();
        }

        computed.Members(code, type.Name, type.Computed, "public");
        code.Blank();
        code.Line("/// <summary>Compares the words.</summary>");
        code.Line("/// <param name=\"other\">The other record.</param>");
        code.Line("/// <returns>Whether both hold equal values.</returns>");
        code.Line($"public bool Equals({type.Name} other) => _raw == other._raw;");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line($"public override bool Equals(object? obj) => obj is {type.Name} other && Equals(other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public override int GetHashCode() => _raw.GetHashCode();");
        code.Blank();
        code.Line("/// <summary>Compares two records by their words.</summary>");
        code.Line("/// <param name=\"left\">The first value.</param>");
        code.Line("/// <param name=\"right\">The second value.</param>");
        code.Line("/// <returns>Whether both are equal.</returns>");
        code.Line($"public static bool operator ==({type.Name} left, {type.Name} right) => left._raw == right._raw;");
        code.Blank();
        code.Line("/// <summary>Compares two records by their words.</summary>");
        code.Line("/// <param name=\"left\">The first value.</param>");
        code.Line("/// <param name=\"right\">The second value.</param>");
        code.Line("/// <returns>Whether they differ.</returns>");
        code.Line($"public static bool operator !=({type.Name} left, {type.Name} right) => left._raw != right._raw;");
        if (bindings)
        {
            code.Blank();
            code.Line($"/// <summary>Wraps the record as the external value <c>:{type.Name}</c> of <see cref=\"GesTypes\"/>; scripts read its fields when they read them.</summary>");
            code.Line("/// <returns>The GES value.</returns>");
            code.Line($"public GesValue ToExternalValue() => GesValue.GesExternal(new GesTypes.{type.Name}__Value(this));");
            code.Blank();
            code.Line($"/// <summary>Reads a <c>:{type.Name}</c> that a script holds.</summary>");
            code.Line("/// <param name=\"value\">The value.</param>");
            code.Line("/// <returns>The record, or null for another value.</returns>");
            code.Line($"public static {type.Name}? FromExternalValue(in GesValue value) => value.ExternalValue is GesTypes.{type.Name}__Value held ? held.Record : null;");
        }

        if (values is not null)
        {
            code.Blank();
            code.Line("/// <summary>Converts the record into a plain GES Record of its fields, as <see cref=\"GesSchemaValues\"/> decodes the bytes of the record:");
            code.Line("/// a lazy Record over a copy of the record; a List of many packed records is faster through their words.</summary>");
            code.Line("/// <returns>The Record, with the computed fields at every depth.</returns>");
            code.Line($"public GesValue ToGesValue() => {values}.LazyValue(this);");
            code.Blank();
            StoredValue(code, values);
            code.Blank();
            code.Line("/// <summary>Reads a Record of this schema, or a Map of only its fields, as <see cref=\"GesSchemaValues\"/> encodes it.</summary>");
            code.Line("/// <param name=\"value\">The value.</param>");
            code.Line("/// <returns>The record.</returns>");
            code.Line("/// <exception cref=\"GesWireException\">A field does not convert: <c>wire.typeMismatch</c> at its path.</exception>");
            code.Line($"public static {type.Name} FromGesValue(GesValue value) => {values}.Read{type.Name}(value, \"\");");
        }

        if (documents is not null)
        {
            code.Blank();
            code.Line($"/// <summary>Reads a record from GES document text with the header <c>:Schema(:{type.Name})</c>, as the records of this file do.</summary>");
            code.Line("/// <param name=\"text\">The document text.</param>");
            code.Line("/// <returns>The record.</returns>");
            code.Line("/// <exception cref=\"GesDocumentException\">The text is no document, names another schema or breaks the schema.</exception>");
            code.Line($"public static {type.Name} FromDocument(string text)");
            code.Open("{");
            code.Line($"var document = {documents.Value.Read}(text, {GesSchemaPlanner.Literal(type.Declared, false)});");
            code.Line("try");
            code.Open("{");
            code.Line("return FromGesValue(document.Value);");
            code.Close();
            code.Line("catch (GesWireException error)");
            code.Open("{");
            code.Line("throw document.Locate(error);");
            code.Close();
            code.Close();
            ToDocument(code, type, documents.Value.Set);
        }

        members?.Invoke(code);
        foreach (var field in fields) Declarations(code, field.Value, support, qualifier);
        code.Close();
    }

    private static void Operators(GesSchemaPlanner.Code code, string name, string what)
    {
        code.Line($"/// <summary>Compares two {what}s by value.</summary>");
        code.Line("/// <param name=\"left\">The first value.</param>");
        code.Line("/// <param name=\"right\">The second value.</param>");
        code.Line("/// <returns>Whether both are null or equal.</returns>");
        code.Line($"public static bool operator ==({name}? left, {name}? right) => left is null ? right is null : left.Equals(right);");
        code.Blank();
        code.Line($"/// <summary>Compares two {what}s by value.</summary>");
        code.Line("/// <param name=\"left\">The first value.</param>");
        code.Line("/// <param name=\"right\">The second value.</param>");
        code.Line("/// <returns>Whether they differ.</returns>");
        code.Line($"public static bool operator !=({name}? left, {name}? right) => !(left == right);");
    }

    private static void Nested(GesModelPlanValue value, List<(string, string)> names, string field)
    {
        if (value.Nested.Length > 0 && !value.Beside) names.Add((value.Nested, GesSchemaPlanner.NestedTypeOrigin + "of the field " + field));
        if (value.Element is not null) Nested(value.Element, names, field);
        foreach (var alternative in value.Alternatives) Nested(alternative, names, field);
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // A union subclass named after a schema hides that schema's type, so its members name schema types with `global::`.
    // Outside its owner, as in the generated type set, a nested type also names the owner.
    internal static string Type(GesModelPlanValue value, string? qualifier = null, string? owner = null)
    {
        var plain = Plain(value, qualifier, owner);
        return value.Nullable ? plain + "?" : plain;
    }

    private static string Plain(GesModelPlanValue value, string? qualifier = null, string? owner = null) => value.Kind switch
    {
        GesModelKind.Boolean => "bool",
        GesModelKind.Number => value.Model.Integer ? "long" : "double",
        GesModelKind.Tag => value.ClosedTag ? Nested(value, qualifier, owner) : "string",
        GesModelKind.Text => "string",
        GesModelKind.Bytes => "byte[]",
        GesModelKind.List => $"List<{Type(value.Element!, qualifier, owner)}>",
        GesModelKind.Dice => "List<int>",
        GesModelKind.Point => "GesPoint",
        GesModelKind.Vector => "GesVector",
        GesModelKind.Box => "GesBox",
        GesModelKind.Poly => "GesPoly",
        GesModelKind.Disc => "GesDisc",
        GesModelKind.Map => "GesDataMap",
        GesModelKind.Values => "GesDataList",
        GesModelKind.TypeValue => "GesTypeReference",
        GesModelKind.Handler => "GesMessageSignature",
        GesModelKind.HandlerSet => "GesHandlerSet",
        GesModelKind.Dependent => "GesDataValue",
        GesModelKind.Handle => (value.Model.Space ?? qualifier) + GesModelPlanner.HandleName(value.Model.Handle),
        GesModelKind.HandleMap => $"Dictionary<{Type(value.Key!, qualifier, owner)}, {Type(value.Element!, qualifier, owner)}>",
        GesModelKind.Schema => (value.Model.Space ?? qualifier) + value.Model.Schema,
        GesModelKind.Temporal => GesTemporalPlan.TypeName(value.Model.Temporal),
        GesModelKind.Failure => value.HasDetails
            ? $"GesModelFailure<{Type(value.Alternatives[0], qualifier, owner)}, {Type(value.Alternatives[1], qualifier, owner)}>"
            : Type(value.Alternatives[0], qualifier, owner),
        _ => Nested(value, qualifier, owner)
    };

    private static string Nested(GesModelPlanValue value, string? qualifier, string? owner)
        => value.TagSet.Length > 0 ? (value.Model.Space ?? qualifier) + value.TagSet
            : value.InUnion ? (value.Space ?? qualifier) + value.Holder + value.Nested
            : value.OwnerSpace is { } space ? space + value.Nested
            : owner is null ? value.Nested : qualifier + owner + "." + value.Nested;

    private static bool IsReference(GesModelPlanValue value) => value.Kind is GesModelKind.Text or GesModelKind.Bytes or GesModelKind.TypeValue or GesModelKind.Handler or GesModelKind.List or GesModelKind.Dice or GesModelKind.Union or GesModelKind.Poly or GesModelKind.HandleMap
        || (value.Kind == GesModelKind.Schema && !value.Model.Packed) || (value.Kind == GesModelKind.Tag && !value.ClosedTag)
        || (value.Kind == GesModelKind.Failure && !value.HasDetails && IsReference(value.Alternatives[0]));

    // A literal default as a native constant; a record calls the constructor of its model.
    private static string Native(GesModelLayout layout, GesModelPlanValue value, GesLayoutDefault fallback, string? qualifier = null, string? owner = null) => fallback.Kind switch
    {
        _ when GesModelPlanner.Fill(value, fallback)
            => $"new {Plain(value, qualifier, owner)}(global::System.Linq.Enumerable.Select<int, {Type(value.Element!, qualifier, owner)}>("
                + $"global::System.Linq.Enumerable.Range(0, {value.Model.Max!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}), "
                + $"_ => {Native(layout, value.Element!, fallback, qualifier, owner)}))",
        GesSchemaDefaultKind.Boolean => fallback.Boolean ? "true" : "false",
        GesSchemaDefaultKind.Tag when value.ClosedTag => Plain(value, qualifier, owner) + "." + GesSchemaPlanner.Pascal(fallback.Value),
        // A date and time default is its canonical text, which the type reads.
        GesSchemaDefaultKind.Text when value.Kind == GesModelKind.Temporal => $"{Plain(value)}.Parse({GesSchemaPlanner.Literal(fallback.Value, false)})!.Value",
        GesSchemaDefaultKind.Tag or GesSchemaDefaultKind.Text => GesSchemaPlanner.Literal(fallback.Value, false),
        GesSchemaDefaultKind.Record => RecordNative(layout, value, fallback, qualifier),
        GesSchemaDefaultKind.Empty => IsData(value) ? "default" : $"new {Plain(value, qualifier, owner)}()",
        _ => GesModelPlanner.Number(value, fallback)
    };

    // A record literal as a call of the model's constructor, which resolves sibling defaults as for any caller: the fields the
    // literal names, and every other parameter without a C# default, before the last field without a schema default, as the
    // field's own literal default, or null for a sibling default or an absent field. A field without a default that the
    // literal leaves out is optional or accepts nothing, so its parameter is nullable.
    private static string RecordNative(GesModelLayout layout, GesModelPlanValue value, GesLayoutDefault fallback, string? qualifier)
    {
        var fields = GesModelPlanner.Fields(layout.Type(value.Model.Schema));
        var named = GesModelPlanner.Entries(layout, value, fallback);
        var trailing = fields.Count;
        while (trailing > 0 && fields[trailing - 1].Field.Default is not null) trailing--;
        var arguments = new List<string>();
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var entry = named.FindIndex(candidate => candidate.Field.Field.Name == field.Field.Name);
            string argument;
            if (entry >= 0) argument = Native(layout, field.Value, named[entry].Value, qualifier, value.Model.Schema);
            else if (index >= trailing) continue;
            else if (field.Field.Default is { Kind: not GesSchemaDefaultKind.Field } own) argument = Native(layout, field.Value, own, qualifier, value.Model.Schema);
            else argument = "null";
            arguments.Add($"{Parameter(field.Base)}: {argument}");
        }

        return $"new {Plain(value, qualifier)}({string.Join(", ", arguments)})";
    }

    // The GES value that a field left out of a Record or Map takes: its literal default, the value of the sibling it names,
    // or else `missing`.
    // A record default reads the value that `defaults` built once for the field.
    private static string Held(GesModelLayout layout, List<GesModelPlanField> fields, int index, string owner, string qualifier, string support, string defaults, Func<int, string> sibling, string missing)
    {
        var field = fields[index];
        var key = $"fields.Get({GesSchemaPlanner.Literal(field.Field.Name, false)})";
        return field.Field.Default switch
        {
            null => missing,
            { Kind: GesSchemaDefaultKind.Field } => $"{key} ?? {sibling(GesModelPlanner.Sibling(fields, field)!.Value)}",
            { Kind: GesSchemaDefaultKind.Tag } fallback when !GesModelPlanner.Fill(field.Value, fallback) => $"{key} ?? GesValue.GesTag({GesSchemaPlanner.Literal(fallback.Value, false)})",
            { Kind: GesSchemaDefaultKind.Record } => $"{key} ?? {defaults}.{field.Base}",
            { Kind: GesSchemaDefaultKind.Empty } => $"{key} ?? {(IsData(field.Value) ? Plain(field.Value) + ".Empty.ToValue()" : "GesValue.GesList(global::System.Array.Empty<GesValue>())")}",
            { } fallback => $"{key} ?? {Encode(field.Value, owner, Native(layout, field.Value, fallback, qualifier, owner), qualifier, support, nullable: false, plain: true)}"
        };
    }

    // A field's GES value inline, following defaults to siblings; nothing when no value or default is left.
    private static string Inline(GesModelLayout layout, List<GesModelPlanField> fields, int index, string owner, string qualifier, string support, string defaults)
        => Held(layout, fields, index, owner, qualifier, support, defaults, sibling => Inline(layout, fields, sibling, owner, qualifier, support, defaults), $"{support}.Field(fields, {GesSchemaPlanner.Literal(fields[index].Field.Name, false)})");

    // The GES values of a type's record defaults in a class of their own, built once on first use, so that a left-out record
    // field neither creates a model nor encodes one on every read.
    private static void Defaults(GesSchemaPlanner.Code code, GesModelLayout layout, List<GesModelPlanField> fields, string name, string owner, string qualifier, string support)
    {
        var records = fields.FindAll(field => field.Field.Default is { Kind: GesSchemaDefaultKind.Record });
        if (records.Count == 0) return;
        code.Line($"// The values of the record defaults of :{owner}, built once.");
        code.Line($"private static class {name}");
        code.Open("{");
        foreach (var field in records)
            code.Line($"internal static readonly GesValue {field.Base} = {Encode(field.Value, owner, Native(layout, field.Value, field.Field.Default!, qualifier), qualifier, support, nullable: false, plain: true)};");
        code.Close();
        code.Blank();
    }

    // The initial value of a field that creates an object, which the parameterless constructor assigns, so that the other
    // constructor, which assigns every field, creates none in vain; null for a constant or no initial value.
    private static string? Allocating(GesModelLayout layout, GesModelPlanField field)
    {
        if (IsData(field.Value)) return null;
        if (field.Field.Default is { Kind: GesSchemaDefaultKind.Record or GesSchemaDefaultKind.Empty } fallback) return Native(layout, field.Value, fallback);
        if (GesModelPlanner.Fill(field.Value, field.Field.Default)) return Native(layout, field.Value, field.Field.Default!);
        if (field.Field.Default is not null || field.Value.Nullable) return null;
        if (field.Value.Kind == GesModelKind.Schema && field.Value.Model.Packed) return null;
        return field.Value.Kind is GesModelKind.List or GesModelKind.Dice or GesModelKind.Schema or GesModelKind.Union or GesModelKind.Poly or GesModelKind.HandleMap ? Initial(field.Value) : null;
    }

    // The zero value of a property that the type's default would not give: empty texts and lists, new records, the first
    // alternative of a union.
    private static string Initial(GesModelPlanValue value)
    {
        if (value.Nullable) return "";
        return value.Kind switch
        {
            GesModelKind.Text or GesModelKind.Tag when !value.ClosedTag => "\"\"",
            GesModelKind.Bytes => "global::System.Array.Empty<byte>()",
            GesModelKind.TypeValue => "GesTypeReference.Parse(\":Type\")",
            GesModelKind.Handler => "GesMessageSignature.Empty",
            GesModelKind.List or GesModelKind.Dice or GesModelKind.HandleMap => $"new {Plain(value)}()",
            GesModelKind.Schema when value.Model.Packed => "",
            GesModelKind.Schema => $"new {value.Model.Space}{value.Model.Schema}()",
            GesModelKind.Union => $"new {(value.InUnion ? value.Space + value.Holder : value.OwnerSpace)}{value.Nested}.{value.Alternatives[0].Label}({Zero(value.Alternatives[0])})",
            GesModelKind.Poly => "new GesPoly(global::System.Array.Empty<GesPoint>())",
            _ => ""
        };
    }

    private static string Zero(GesModelPlanValue value)
    {
        if (value.Nullable) return "null";
        return value.Kind switch
        {
            GesModelKind.Failure => value.HasDetails ? $"new {Plain(value)}({Zero(value.Alternatives[0])})" : Zero(value.Alternatives[0]),
            GesModelKind.Boolean => "false",
            GesModelKind.Number => value.Model.Integer ? "0L" : "0d",
            GesModelKind.Tag when value.ClosedTag => $"default({(value.InUnion ? Plain(value) : value.Nested)})",
            GesModelKind.Flags => $"default({(value.InUnion ? Plain(value) : value.Nested)})",
            GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Disc or GesModelKind.Map or GesModelKind.Values or GesModelKind.HandlerSet or GesModelKind.Dependent or GesModelKind.Handle or GesModelKind.Temporal => $"default({Plain(value)})",
            _ => Initial(value)
        };
    }

    // Nested lists compare and hash through lambdas whose parameters are numbered by depth: x0 and y0, then x1 and y1.
    private static string Equal(GesModelPlanValue value, string left, string right, string support, int depth = 0, string? qualifier = null)
    {
        if (value.Kind is GesModelKind.List or GesModelKind.Dice)
            return $"{support}.ListEquals({left}, {right}, {Comparer(value, support, depth, qualifier)})";
        if (value.Kind == GesModelKind.HandleMap)
            return $"{support}.MapEquals({left}, {right}, {Comparer(value, support, depth, qualifier)})";
        if (value.Kind == GesModelKind.Bytes) return $"{support}.BytesEquals({left}, {right})";
        return $"EqualityComparer<{Type(value, qualifier)}>.Default.Equals({left}, {right})";
    }

    private static string Comparer(GesModelPlanValue list, string support, int depth, string? qualifier)
    {
        var (x, y) = ("x" + depth.ToString(CultureInfo.InvariantCulture), "y" + depth.ToString(CultureInfo.InvariantCulture));
        if (list.Kind == GesModelKind.Dice) return $"({x}, {y}) => {x} == {y}";
        return $"({x}, {y}) => {Equal(list.Element!, x, y, support, depth + 1, qualifier)}";
    }

    private static string Hash(GesModelPlanValue value, string expression, string support, int depth = 0) => value.Kind switch
    {
        GesModelKind.List or GesModelKind.Dice => $"{support}.ListHash({expression}, {ElementHash(value, support, depth)})",
        GesModelKind.HandleMap => $"{support}.MapHash({expression}, {ElementHash(value, support, depth)})",
        GesModelKind.Bytes => $"{support}.BytesHash({expression})",
        GesModelKind.Number when !value.Model.Integer => $"{support}.Hash({expression})",
        _ when IsReference(value) || value.Nullable => $"({expression}?.GetHashCode() ?? 0)",
        _ => $"{expression}.GetHashCode()"
    };

    private static string ElementHash(GesModelPlanValue list, string support, int depth)
    {
        var x = "x" + depth.ToString(CultureInfo.InvariantCulture);
        return list.Kind == GesModelKind.Dice ? $"{x} => {x}" : $"{x} => " + Hash(list.Element!, x, support, depth + 1);
    }

    // The nested types of a value, in its record; those of a named union, beside the records in the unit of that union.
    private static void Declarations(GesSchemaPlanner.Code code, GesModelPlanValue value, string support, string qualifier, string? union = null, string access = "public")
    {
        if (value.InUnion && (union is null || (value.Union.Length > 0 && value.Union != union))) return;
        var top = value.Union.Length > 0 && value.Union == union;
        if (value.ClosedTag)
        {
            if (value.TagSet.Length > 0) return;
            code.Blank();
            TagEnum(code, value.Nested, value.Model.Tags, access, "/// <summary>The tags, in declared order.</summary>");
        }
        else if (value.Kind == GesModelKind.Flags)
        {
            var members = new List<(string, string)>();
            foreach (var member in value.Model.Tags) members.Add((GesSchemaPlanner.Pascal(member), "the member #" + member));
            GesSchemaPlanner.Unique(value.Nested, members);
            GesCSharpEmitter.FlagsDeclaration(code, value.Nested, value.Model.Tags, access);
        }
        else if (value.Kind == GesModelKind.Union) Union(code, value, support, qualifier, union, access, top);
        else if (value.Kind == GesModelKind.Failure) Declarations(code, value.Alternatives[0], support, qualifier, union, access);
        else if (value.Element is not null) Declarations(code, value.Element, support, qualifier, union, access);
    }

    // A closed Tag's enum, nested in its record or, for a named tag set, declared once beside the records.
    private static void TagEnum(GesSchemaPlanner.Code code, string name, List<string> tags, string access, string summary)
    {
        var members = new List<(string, string)>();
        foreach (var tag in tags) members.Add((GesSchemaPlanner.Pascal(tag), "the tag #" + tag));
        GesSchemaPlanner.Unique(name, members);
        code.Line(summary);
        code.Line($"{access} enum {name}");
        code.Open("{");
        foreach (var tag in tags)
        {
            code.Line($"/// <summary>The tag <c>#{tag}</c>.</summary>");
            code.Line(GesSchemaPlanner.Pascal(tag) + ",");
        }

        code.Close();
    }

    private static void Union(GesSchemaPlanner.Code code, GesModelPlanValue value, string support, string qualifier, string? union, string access, bool top)
    {
        var names = new List<(string, string)>();
        foreach (var reserved in Reserved) names.Add((reserved, "the inherited member " + reserved));
        foreach (var alternative in value.Alternatives) names.Add((alternative.Label, "the alternative " + alternative.Label));
        GesSchemaPlanner.Unique(value.Nested, names);
        if (!top) code.Blank();
        code.Line(top ? $"/// <summary>The union <c>:{value.Union}</c>: its alternatives, one sealed subclass each, in declared order.</summary>" : "/// <summary>The alternatives, one sealed subclass each, in declared order.</summary>");
        code.Line($"{access} abstract class {value.Nested} : IEquatable<{value.Nested}>");
        code.Open("{");
        code.Line($"private {value.Nested}()");
        code.Open("{");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Compares the alternative and its value.</summary>");
        code.Line("/// <param name=\"other\">The other value.</param>");
        code.Line("/// <returns>Whether both are the same alternative with equal values.</returns>");
        code.Line($"public abstract bool Equals({value.Nested}? other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line($"public override bool Equals(object? obj) => obj is {value.Nested} other && Equals(other);");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("public abstract override int GetHashCode();");
        code.Blank();
        Operators(code, value.Nested, "value");
        for (var index = 0; index < value.Alternatives.Count; index++)
        {
            var alternative = value.Alternatives[index];
            var type = Type(alternative, qualifier);
            code.Blank();
            code.Line($"/// <summary>The alternative <c>:{alternative.Label}</c>.</summary>");
            code.Line($"public sealed class {alternative.Label} : {value.Nested}");
            code.Open("{");
            if (alternative.HasDetails)
            {
                var (tag, details) = (Type(alternative.Alternatives[0], qualifier), Type(alternative.Alternatives[1], qualifier));
                code.Line("/// <summary>Creates the alternative from a reason.</summary>");
                code.Line("/// <param name=\"tag\">The reason.</param>");
                code.Line("/// <param name=\"details\">What the failure says about it, or null.</param>");
                code.Line($"public {alternative.Label}({tag} tag, {details} details = null)");
                code.Open("{");
                code.Line($"Value = new {type}(tag, details);");
                code.Close();
                code.Blank();
            }

            code.Line("/// <summary>Creates the alternative.</summary>");
            code.Line("/// <param name=\"value\">Its value.</param>");
            code.Line($"public {alternative.Label}({type} value)");
            code.Open("{");
            code.Line("Value = value;");
            code.Close();
            code.Blank();
            code.Line("/// <summary>Gets or sets the value.</summary>");
            code.Line($"public {type} Value {{ get; set; }}");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line($"public override bool Equals({value.Nested}? other) => other is {alternative.Label} alternative && {Equal(alternative, "Value", "alternative.Value", support, 0, qualifier)};");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line($"public override int GetHashCode() => unchecked(({index.ToString(CultureInfo.InvariantCulture)} * 397) ^ {Hash(alternative, "Value", support)});");
            code.Close();
        }

        if (top) foreach (var alternative in value.Alternatives) Declarations(code, alternative, support, qualifier, union, "public");
        code.Close();
        if (!top) foreach (var alternative in value.Alternatives) Declarations(code, alternative, support, qualifier, union, access);
    }

    // Equality and hashing helpers of the file, named after its header so that two generated files can share a namespace, and
    // the conversions that the script bindings and the plain values share.
    private static void Support(GesSchemaPlanner.Code code, string name, bool conversions, bool geometry, bool data, bool open, bool handleMaps, bool typeValues, bool failures,
        List<(string Owner, GesModelPlanValue Value)> closedTags, string qualifier)
    {
        code.Line($"/// <summary>Value equality of lists and numbers{(conversions ? " and GES value conversions" : "")} for the models of this file.</summary>");
        code.Line($"internal static class {name}");
        code.Open("{");
        code.Line("/// <summary>Hashes a number so that 0 and -0, which compare equal, hash alike.</summary>");
        code.Line("internal static int Hash(double value) => value == 0 ? 0 : value.GetHashCode();");
        code.Blank();
        code.Line("/// <summary>Hashes an optional number.</summary>");
        code.Line("internal static int Hash(double? value) => value is { } present ? Hash(present) : 0;");
        code.Blank();
        code.Line("/// <summary>Compares two lists element by element.</summary>");
        code.Line("internal static bool ListEquals<T>(List<T>? left, List<T>? right, Func<T, T, bool> equals)");
        code.Open("{");
        code.Line("if (ReferenceEquals(left, right)) return true;");
        code.Line("if (left is null || right is null || left.Count != right.Count) return false;");
        code.Line("for (var index = 0; index < left.Count; index++)");
        code.Line("    if (!equals(left[index], right[index])) return false;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Hashes a list from its elements.</summary>");
        code.Line("internal static int ListHash<T>(List<T>? list, Func<T, int> hash)");
        code.Open("{");
        code.Line("if (list is null) return 0;");
        code.Line("unchecked");
        code.Open("{");
        code.Line("var result = 19;");
        code.Line("foreach (var item in list) result = (result * 31) + hash(item);");
        code.Line("return result;");
        code.Close();
        code.Close();
        code.Blank();
        code.Line("/// <summary>Compares two byte arrays by their bytes.</summary>");
        code.Line("internal static bool BytesEquals(byte[]? left, byte[]? right)");
        code.Line("    => ReferenceEquals(left, right) || left is not null && right is not null && new ReadOnlySpan<byte>(left).SequenceEqual(right);");
        code.Blank();
        code.Line("/// <summary>Hashes a byte array from its bytes.</summary>");
        code.Line("internal static int BytesHash(byte[]? bytes)");
        code.Open("{");
        code.Line("if (bytes is null) return 0;");
        code.Line("unchecked");
        code.Open("{");
        code.Line("var result = 19;");
        code.Line("foreach (var item in bytes) result = (result * 31) + item;");
        code.Line("return result;");
        code.Close();
        code.Close();
        if (conversions) Helpers(code);
        if (conversions && failures) FailureHelpers(code);
        if (conversions && data)
        {
            code.Blank();
            code.Line("internal static bool Map(in GesValue value, out GesDataMap result) => Read(GesDataMap.FromValue(value), out result);");
            code.Blank();
            code.Line("internal static bool Values(in GesValue value, out GesDataList result) => Read(GesDataList.FromValue(value), out result);");
        }

        if (conversions && open)
        {
            code.Blank();
            code.Line("/// <summary>Takes the fields that an open schema does not declare, without those that hold nothing, and gives the name of the first");
            code.Line("/// that holds no data, or null.</summary>");
            code.Line("internal static string? Added(GesValueMap fields, string[] declared, out GesDataMap added)");
            code.Open("{");
            code.Line("added = default;");
            code.Line("List<string>? keys = null;");
            code.Line("var values = new List<GesValue>();");
            code.Line("for (var index = 0; index < fields.Length; index++)");
            code.Open("{");
            code.Line("var key = fields.KeyAt(index);");
            code.Line("if (global::System.Array.IndexOf(declared, key) >= 0) continue;");
            code.Line("var value = fields.ValueAt(index);");
            code.Line("if (value.IsNothing) continue;");
            code.Line("if (GesDataValue.FromValue(value) is null) return key;");
            code.Line("(keys ??= new List<string>()).Add(key);");
            code.Line("values.Add(value);");
            code.Close();
            code.Blank();
            code.Line("if (keys is not null) added = GesDataMap.FromValue(GesValue.GesMap(keys.ToArray(), values.ToArray())).GetValueOrDefault();");
            code.Line("return null;");
            code.Close();
            code.Blank();
            code.Line("/// <summary>A Record or Map with the fields that the schema of this file does not declare.</summary>");
            code.Line("internal static GesValue WithAdded(in GesValue value, string[] declared, GesDataMap added)");
            code.Open("{");
            code.Line("if (added.Length == 0) return value;");
            code.Line("var fields = value.AsMap()!;");
            code.Line("var keys = new string[fields.Length + added.Length];");
            code.Line("var values = new GesValue[keys.Length];");
            code.Line("for (var index = 0; index < fields.Length; index++)");
            code.Open("{");
            code.Line("keys[index] = fields.KeyAt(index);");
            code.Line("values[index] = fields.ValueAt(index);");
            code.Close();
            code.Blank();
            code.Line("for (var index = 0; index < added.Length; index++)");
            code.Open("{");
            code.Line("var key = added.KeyAt(index);");
            code.Line("if (global::System.Array.IndexOf(declared, key) >= 0) throw new global::System.InvalidOperationException(\"The added field '\" + key + \"' takes the name of a field that the schema declares.\");");
            code.Line("keys[fields.Length + index] = key;");
            code.Line("values[fields.Length + index] = added.ValueAt(index);");
            code.Close();
            code.Blank();
            code.Line("return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);");
            code.Close();
        }

        if (conversions && typeValues)
        {
            code.Blank();
            code.Line("internal static bool Type(in GesValue value, out GesTypeReference result)");
            code.Open("{");
            code.Line("result = value.TypeReference!;");
            code.Line("return result is not null;");
            code.Close();
            code.Blank();
            code.Line("internal static bool Handler(in GesValue value, out GesMessageSignature result)");
            code.Open("{");
            code.Line("result = value.Handler!;");
            code.Line("return result is not null;");
            code.Close();
            code.Blank();
            code.Line("internal static bool HandlerSet(in GesValue value, out GesHandlerSet result) => Read(GesHandlerSet.FromValue(value), out result);");
            code.Blank();
            code.Line("internal static bool Data(in GesValue value, out GesDataValue result) => Read(GesDataValue.FromValue(value), out result);");
        }

        if (conversions && geometry)
        {
            code.Blank();
            code.Line("internal static bool Box(in GesValue value, GesQuantityUnit unit, out GesBox result) => Read(GesBox.FromValue(value, unit), out result);");
            code.Blank();
            code.Line("internal static bool Disc(in GesValue value, GesQuantityUnit unit, out GesDisc result) => Read(GesDisc.FromValue(value, unit), out result);");
            code.Blank();
            code.Line("internal static bool Poly(in GesValue value, GesQuantityUnit unit, out GesPoly result)");
            code.Open("{");
            code.Line("result = GesPoly.FromValue(value, unit)!;");
            code.Line("return result is not null;");
            code.Close();
        }

        if (handleMaps) HandleHelpers(code, conversions);
        if (conversions) TagTables(code, closedTags, qualifier);
        code.Close();
    }

    // One checked Tag value per case of each closed Tag, made once, so that converting a case checks no name and allocates
    // nothing; a value outside the enum converts to nothing.
    private static void TagTables(GesSchemaPlanner.Code code, List<(string Owner, GesModelPlanValue Value)> closedTags, string qualifier)
    {
        foreach (var (owner, value) in closedTags)
        {
            var name = Nested(value, qualifier, owner);
            var table = GesModelPlanner.ConversionName(owner, value) + "Tags";
            var tags = value.Model.Tags;
            code.Blank();
            code.Line($"private static readonly GesValue[] {table} = {{ {string.Join(", ", tags.ConvertAll(tag => $"GesValue.GesTag({GesSchemaPlanner.Literal(tag, false)})"))} }};");
            code.Blank();
            code.Line($"internal static GesValue Tag({name} value) => (uint)value < {Depth(tags.Count)}u ? {table}[(int)value] : GesValue.GesNothing();");
        }
    }

    private static string UnitName(string unit) => "GesQuantityUnit.Unit" + GesSchemaPlanner.Pascal(unit);

    private static bool IsValueType(GesModelPlanValue value)
        => value.Kind is GesModelKind.Boolean or GesModelKind.Number or GesModelKind.Handle or GesModelKind.HandlerSet or GesModelKind.Dependent or GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Disc or GesModelKind.Flags or GesModelKind.Temporal
        || IsData(value) || value.ClosedTag || (value.Kind == GesModelKind.Schema && value.Model.Packed)
        || (value.Kind == GesModelKind.Failure && (value.HasDetails || IsValueType(value.Alternatives[0])));

    // Free data: a Map or an untyped List of GES values, held by the struct GesDataMap or GesDataList.
    private static bool IsData(GesModelPlanValue value) => value.Kind is GesModelKind.Map or GesModelKind.Values;

    private static string Depth(int depth) => depth.ToString(CultureInfo.InvariantCulture);

    // Converts a native value to a GES value; nullable values pattern-match a numbered variable.
    // A plain value holds nested records as Records rather than as the external values of the bindings. Pattern variables
    // start with `pattern`, so that statements in one scope keep them apart. `stored` names the Boolean that chooses a nested
    // record's stored value, without computed fields, in a plain value; null gives the full value.
    private static string Encode(GesModelPlanValue value, string owner, string expression, string qualifier, string support, int depth = 0, bool nullable = true, bool plain = false, string pattern = "v",
        string? stored = null)
    {
        if (nullable && value.Nullable)
            return $"{expression} is {{ }} {pattern}{Depth(depth)} ? {Encode(value, owner, pattern + Depth(depth), qualifier, support, depth + 1, false, plain, pattern, stored)} : GesValue.GesNothing()";
        return value.Kind switch
        {
            GesModelKind.Boolean => $"GesValue.GesBoolean({expression})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $"GesValue.GesPercentage({expression})",
            GesModelKind.Number when value.Model.Integer => $"GesValue.GesInteger({expression}, {UnitName(value.Model.Unit)})",
            GesModelKind.Number => $"GesValue.GesFloat({expression}, {UnitName(value.Model.Unit)})",
            GesModelKind.Text => $"GesValue.GesText({expression})",
            GesModelKind.Bytes => $"GesValue.GesBytes({expression})",
            GesModelKind.Tag when value.ClosedTag => $"{support}.Tag({expression})",
            GesModelKind.Tag => $"{support}.Tag({expression})",
            GesModelKind.List => $"{support}.List({expression}, x{Depth(depth)} => {Encode(value.Element!, owner, "x" + Depth(depth), qualifier, support, depth + 1, plain: plain, pattern: pattern, stored: stored)})",
            GesModelKind.Dice => $"{support}.Dice({expression})",
            GesModelKind.Handle => $"{expression}.ToValue({(value.Model.Versioned ? "true" : "false")})",
            GesModelKind.HandleMap => $"{support}.HandleMap({expression}, k{Depth(depth)} => k{Depth(depth)}.ToValue(false), "
                + $"x{Depth(depth)} => {Encode(value.Element!, owner, "x" + Depth(depth), qualifier, support, depth + 1, plain: plain, pattern: pattern, stored: stored)})",
            GesModelKind.Map or GesModelKind.Values or GesModelKind.HandlerSet or GesModelKind.Dependent => $"{expression}.ToValue()",
            GesModelKind.TypeValue => $"GesValue.GesType({expression})",
            GesModelKind.Handler => $"GesValue.GesHandler({expression})",
            GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Poly or GesModelKind.Disc => $"{expression}.ToValue({UnitName(value.Model.Unit)})",
            GesModelKind.Temporal => $"GesValue.{GesTemporalPlan.TypeName(value.Model.Temporal)}({expression})",
            // The values class gives a nested record as its eager Record, not as a lazy one.
            GesModelKind.Schema when plain && stored is not null => $"Value({expression}, {stored})",
            GesModelKind.Schema => plain ? $"{expression}.ToGesValue()" : $"{expression}.ToExternalValue()",
            GesModelKind.Failure when value.HasDetails => $"{support}.Failure({Encode(value.Alternatives[0], owner, expression + ".Tag", qualifier, support)}, "
                + $"{Encode(value.Alternatives[1], owner, expression + ".Details", qualifier, support, depth, plain: plain, pattern: pattern, stored: stored)})",
            GesModelKind.Failure => $"{support}.Failure({Encode(value.Alternatives[0], owner, expression, qualifier, support)})",
            _ when plain && stored is not null && value.HoldsSchema => $"Value({expression}, {stored})",
            _ => $"Value({expression})"
        };
    }

    // A condition that converts a GES value into the `out` target, false when it does not convert.
    private static string Decode(GesModelPlanValue value, string owner, string expression, string target, string qualifier, string support, int depth = 0, bool nullable = true)
    {
        if (nullable && value.Nullable)
        {
            var inner = $"(in GesValue x{Depth(depth)}, out {Plain(value, qualifier, owner)} y{Depth(depth)}) => {Decode(value, owner, "x" + Depth(depth), "out y" + Depth(depth), qualifier, support, depth + 1, false)}";
            return $"{support}.{(IsValueType(value) ? "OptionalValue" : "OptionalObject")}{(value.TakesFailure ? "OrFailure" : "")}({expression}, {inner}, {target})";
        }

        return value.Kind switch
        {
            GesModelKind.Boolean => $"{support}.Boolean({expression}, {target})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $"{support}.Percentage({expression}, {target})",
            GesModelKind.Number when value.Model.Integer => $"{support}.Integer({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Number => $"{support}.Number({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Text => $"{support}.Text({expression}, {target})",
            GesModelKind.Bytes => $"{support}.Bytes({expression}, {target})",
            GesModelKind.Tag when value.ClosedTag => $"Decode{GesModelPlanner.ConversionName(owner, value)}({expression}, {target})",
            GesModelKind.Tag => $"{support}.Tag({expression}, {target})",
            GesModelKind.List => $"{support}.List({expression}, (in GesValue x{Depth(depth)}, out {Type(value.Element!, qualifier, owner)} y{Depth(depth)}) => "
                + $"{Decode(value.Element!, owner, "x" + Depth(depth), "out y" + Depth(depth), qualifier, support, depth + 1)}, {target})",
            GesModelKind.Dice => $"{support}.Dice({expression}, {target})",
            GesModelKind.Handle => $"{Plain(value, qualifier, owner)}.Read({expression}, {(value.Model.Versioned ? "true" : "false")}, {target})",
            GesModelKind.HandleMap => $"{support}.HandleMap({expression}, "
                + $"(in GesValue k{Depth(depth)}, out {Type(value.Key!, qualifier, owner)} h{Depth(depth)}) => "
                + $"{Decode(value.Key!, owner, "k" + Depth(depth), "out h" + Depth(depth), qualifier, support, depth + 1)}, "
                + $"(in GesValue x{Depth(depth)}, out {Type(value.Element!, qualifier, owner)} y{Depth(depth)}) => "
                + $"{Decode(value.Element!, owner, "x" + Depth(depth), "out y" + Depth(depth), qualifier, support, depth + 1)}, "
                + $"{target})",
            GesModelKind.Map => $"{support}.Map({expression}, {target})",
            GesModelKind.Values => $"{support}.Values({expression}, {target})",
            GesModelKind.TypeValue => $"{support}.Type({expression}, {target})",
            GesModelKind.Handler => $"{support}.Handler({expression}, {target})",
            GesModelKind.HandlerSet => $"{support}.HandlerSet({expression}, {target})",
            GesModelKind.Dependent => $"{support}.Data({expression}, {target})",
            GesModelKind.Point => $"{support}.Point({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Vector => $"{support}.Vector({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Box => $"{support}.Box({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Poly => $"{support}.Poly({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Disc => $"{support}.Disc({expression}, {UnitName(value.Model.Unit)}, {target})",
            GesModelKind.Schema => $"Decode{value.Model.Schema}({expression}, {target})",
            GesModelKind.Failure => $"{support}.Failure({expression}, {string.Join(", ", value.Alternatives.ConvertAll(part => $"(in GesValue x{Depth(depth)}, out {Type(part, qualifier, owner)} y{Depth(depth)}) => "
                + Decode(part, owner, "x" + Depth(depth), "out y" + Depth(depth), qualifier, support, depth + 1)))}, {target})",
            GesModelKind.Temporal => $"{support}.Read({(expression.Contains(' ') ? "(" + expression + ")" : expression)}.As{value.Model.Temporal}(), {target})",
            _ => $"Decode{GesModelPlanner.ConversionName(owner, value)}({expression}, {target})"
        };
    }

    // Whether reading a value descends into it, so that a failure inside reports its own path: a nested record or a list.
    private static bool Descends(GesModelPlanValue value) => value.Kind is GesModelKind.Schema or GesModelKind.List;

    // An expression that reads a value that descends, or throws wire.typeMismatch at the path of the part that does not convert:
    // a nested record's field, or a list element with `[]`, as the value path names them.
    private static string Read(GesModelPlanValue value, string owner, string expression, string path, string qualifier, string support, int depth = 0, bool nullable = true)
    {
        var x = "x" + Depth(depth);
        var p = "p" + Depth(depth);
        // A packed model is a struct, which the reference-type ReadOptional cannot return as absent.
        if (nullable && value.Nullable) return $"{(value.Kind == GesModelKind.Schema && value.Model.Packed ? "ReadOptionalValue" : "ReadOptional")}({expression}, {path}, "
            + $"(in GesValue {x}, string {p}) => {Read(value, owner, x, p, qualifier, support, depth + 1, false)})";
        if (value.Kind == GesModelKind.Schema) return $"Read{value.Model.Schema}({expression}, {path})";
        var element = Descends(value.Element!)
            ? Read(value.Element!, owner, x, p, qualifier, support, depth + 1)
            : $"{Decode(value.Element!, owner, x, "out var y" + Depth(depth), qualifier, support, depth + 1)} ? y{Depth(depth)} : throw Failure({x}, {p})";
        return $"ReadList({expression}, {path}, (in GesValue {x}, string {p}) => {element})";
    }

    private static string Definition(string name, GesModelPlanValue value, string kind)
    {
        var (declared, unit, typeName) = GesModelPlanner.Declared(value);
        if (declared is null) return $"new GesExternalType{kind}Definition({GesSchemaPlanner.Literal(name, false)}, {GesSchemaPlanner.Literal(typeName!, false)})";
        var kindName = "GesBytecodeTypeKind." + declared;
        return unit == "none" ? $"new GesExternalType{kind}Definition({GesSchemaPlanner.Literal(name, false)}, {kindName})" : $"new GesExternalType{kind}Definition({GesSchemaPlanner.Literal(name, false)}, {kindName}, {UnitName(unit)})";
    }

    // A computed field reads like a field of its type; scripts cannot set it.
    private static string ComputedDefinition(GesResolvedComputed field) => field.Kind switch
    {
        GesSchemaTypeKind.Boolean => $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.Boolean)",
        GesSchemaTypeKind.Percentage => $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.Percentage)",
        GesSchemaTypeKind.Quantity => $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.Float, {UnitName(field.Unit.ToTypeName())})",
        GesSchemaTypeKind.Vector or GesSchemaTypeKind.Point => field.Unit == GesQuantityUnit.UnitNone
            ? $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.{field.Kind})"
            : $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.{field.Kind}, {UnitName(field.Unit.ToTypeName())})",
        GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc or GesSchemaTypeKind.Poly => $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, {GesSchemaPlanner.Literal(field.Kind.ToString(), false)})",
        _ => $"new GesExternalTypeFieldDefinition({GesSchemaPlanner.Literal(field.Name, false)}, GesBytecodeTypeKind.Float)"
    };

    // The test for a value that is absent: a plain nothing, since a failure says why there is none (specs/Schemas.md#failures).
    private static string Absent(string value, bool failures) => value + (failures ? " is { IsNothing: true, IsFailure: false }" : ".IsNothing");

    private static void Conversions(GesModelPlanValue value, List<GesModelPlanValue> found)
    {
        if (value.Kind is GesModelKind.Union or GesModelKind.Flags || value.ClosedTag) found.Add(value);
        if (value.Element is not null) Conversions(value.Element, found);
        foreach (var alternative in value.Alternatives) Conversions(alternative, found);
    }

    // The plain values of the models: a Record of each schema with its fields, as the value path decodes the bytes of a record,
    // so that wire records read them and give them back. An eager Record lists its fields in canonical order.
    private static void Values(GesSchemaPlanner.Code code, GesModelLayout layout, string name, string qualifier, string support, GesComputedEmitter computed)
    {
        code.Line("/// <summary>The plain GES values of the models of this file, as <see cref=\"GesSchemaValues\"/> reads and writes them.</summary>");
        code.Line($"internal static class {name}");
        code.Open("{");
        var first = true;
        var emitted = new HashSet<string>(System.StringComparer.Ordinal);
        var lazy = GesModelPlanner.LazyRecords(layout);
        var failures = GesModelPlanner.UsesFailures(layout);
        foreach (var type in layout.Types)
        {
            var fields = GesModelPlanner.Fields(type);
            var record = (type.Space ?? qualifier) + type.Name;
            var names = type.Name + "Fields";
            var source = lazy.Contains(type.Name) ? type.Name + "__Source" : null;
            if (!first) code.Blank();
            first = false;
            code.Line($"private static readonly string[] {names} = {{ {string.Join(", ", fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, false)))} }};");
            code.Blank();
            // A value also carries the computed fields, as decoding the record's bytes gives them; reading ignores them.
            // An open schema also tells its declared names from the added ones by them, its computed names included.
            var keys = names;
            if (type.Computed.Length > 0 && (!type.Shared || type.Open))
            {
                keys = type.Name + "Keys";
                var keyNames = fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, false));
                foreach (var field in type.Computed) keyNames.Add(GesSchemaPlanner.Literal(field.Name, false));
                code.Line($"private static readonly string[] {keys} = {{ {string.Join(", ", keyNames)} }};");
                code.Blank();
            }

            Defaults(code, layout, fields, type.Name + "Defaults", type.Name, qualifier, support);
            var schema = type.Kind == GesSchemaKind.Schema;
            // A set reads its parameters with the message it carries, which its constructor takes first.
            var carried = type.Kind != GesSchemaKind.Messages ? "" : fields.Count > 0 ? "message, " : "message";
            if (schema && type.Shared)
            {
                // A used part writes itself, with the other generation's helpers for its computed fields.
                code.Line($"internal static GesValue Value({record} record, bool stored) => stored ? record.ToStoredValue() : record.ToGesValue();");
                code.Blank();
            }
            else if (schema)
            {
                // One statement per field, so that the pattern variables of optional fields stay apart. The values stand in canonical
                // order, so that the runtime takes the keys without sorting them.
                // A stored value leaves out the computed fields at every depth, as a store keeps the record.
                var absentable = GesModelPlanner.Absentable(type, fields);
                var plainNames = fields.ConvertAll(field => field.Field.Name);
                var plain = GesModelPlanner.CanonicalOrder(plainNames);
                var plainAt = GesModelPlanner.Positions(plain);
                var fullNames = new List<string>(plainNames);
                foreach (var field in type.Computed) fullNames.Add(field.Name);
                var full = GesModelPlanner.CanonicalOrder(fullNames);
                var fullAt = GesModelPlanner.Positions(full);
                var plainKeys = names;
                if (!GesModelPlanner.Declared(plain))
                {
                    plainKeys = type.Name + "__Canonical";
                    code.Line($"private static readonly string[] {plainKeys} = {{ {string.Join(", ", System.Array.ConvertAll(plain, index => GesSchemaPlanner.Literal(plainNames[index], false)))} }};");
                    code.Blank();
                }

                var fullKeys = plainKeys;
                if (type.Computed.Length > 0 && GesModelPlanner.Declared(full)) fullKeys = keys;
                else if (type.Computed.Length > 0)
                {
                    fullKeys = type.Name + "__CanonicalKeys";
                    code.Line($"private static readonly string[] {fullKeys} = {{ {string.Join(", ", System.Array.ConvertAll(full, index => GesSchemaPlanner.Literal(fullNames[index], false)))} }};");
                    code.Blank();
                }

                var plainAbsent = GesModelPlanner.Positioned(absentable, plainAt);
                var fullAbsent = GesModelPlanner.Positioned(absentable, fullAt);
                var fullAbsentName = type.Name + "Absentable";
                if (absentable.Count > 0)
                {
                    code.Line($"private static readonly int[] {type.Name}Absentable = {{ {string.Join(", ", plainAbsent.ConvertAll(index => index.ToString(CultureInfo.InvariantCulture)))} }};");
                    code.Blank();
                    if (type.Computed.Length > 0 && string.Join(",", fullAbsent) != string.Join(",", plainAbsent))
                    {
                        fullAbsentName = type.Name + "__KeyAbsentable";
                        code.Line($"private static readonly int[] {fullAbsentName} = {{ {string.Join(", ", fullAbsent.ConvertAll(index => index.ToString(CultureInfo.InvariantCulture)))} }};");
                        code.Blank();
                    }
                }

                string Declared(string keyList, string absent) => absentable.Count == 0
                    ? $"GesValue.GesRecord({GesSchemaPlanner.Literal(type.Declared, false)}, {keyList}, values)"
                    : $"Present({GesSchemaPlanner.Literal(type.Declared, false)}, {keyList}, values, {absent})";
                string Record(string keyList, string absent) => type.Open ? $"{support}.WithAdded({Declared(keyList, absent)}, {keys}, record.AddedFields)" : Declared(keyList, absent);

                code.Line($"internal static GesValue Value({record} record, bool stored)");
                code.Open("{");
                var count = fields.Count.ToString(CultureInfo.InvariantCulture);
                var total = (fields.Count + type.Computed.Length).ToString(CultureInfo.InvariantCulture);
                code.Line(type.Computed.Length == 0 ? $"var values = new GesValue[{count}];" : $"var values = new GesValue[stored ? {count} : {total}];");
                for (var position = 0; position < fields.Count; position++)
                {
                    var index = plain[position];
                    var target = type.Computed.Length == 0 || fullAt[index] == position ? Depth(position) : $"stored ? {Depth(position)} : {Depth(fullAt[index])}";
                    code.Line($"values[{target}] = {Encode(fields[index].Value, type.Name, "record." + fields[index].Base, qualifier, support, plain: true, pattern: "value" + Depth(index) + "_", stored: "stored")};");
                }

                if (type.Computed.Length == 0) code.Line($"return {Record(plainKeys, type.Name + "Absentable")};");
                else
                {
                    code.Line($"if (stored) return {Record(plainKeys, type.Name + "Absentable")};");
                    for (var index = 0; index < type.Computed.Length; index++)
                    {
                        var field = type.Computed[index];
                        var unit = UnitName(field.Kind == GesSchemaTypeKind.Quantity || field.IsSpatial ? field.Unit.ToTypeName() : "none");
                        code.Line($"values[{Depth(fullAt[fields.Count + index])}] = {computed.HelperName}.ToGesValue({computed.ValueOf("record", type.Name, field)}, {unit});");
                    }

                    code.Line($"return {Record(fullKeys, fullAbsentName)};");
                }

                code.Close();
                code.Blank();
                if (source is not null) Lazy(code, type, record, source);
            }

            if (source is not null) Source(code, layout, type, fields, record, source, keys, qualifier, support, computed, lazy);
            code.Line($"internal static {record} Read{type.Name}(in GesValue value, string path{(carried.Length > 0 ? $", {record}.Case message" : "")})");
            code.Open("{");
            if (source is not null) code.Line($"if (value.RecordSource is {source} source && Decode{type.Name}(source, out var held)) return held;");
            code.Line($"var fields = {RecordFields(type, names)} ?? throw Failure(value, path);");
            var fits = PackedFits(type, fields);
            foreach (var index in GesModelPlanner.ReadOrder(fields))
            {
                var field = fields[index];
                var literal = GesSchemaPlanner.Literal(field.Field.Name, false);
                var held = "value" + Depth(index);
                var missing = field.Value.Nullable ? $"{support}.Field(fields, {literal})" : $"Required(fields, {literal}, path)";
                code.Line($"var {held} = {Held(layout, fields, index, type.Name, qualifier, support, type.Name + "Defaults", sibling => "value" + Depth(sibling), missing)};");
                if (Descends(field.Value)) code.Line($"var field{Depth(index)} = {Read(field.Value, type.Name, held, $"Path(path, {literal})", qualifier, support)};");
                else code.Line($"if (!{Decode(field.Value, type.Name, held, "out var field" + Depth(index), qualifier, support)}) throw Failure({held}, Path(path, {literal}));");
                // A value of a packed field's type outside its range is the value path's error, where the setter would throw.
                if (fits[index] is { } check) code.Line($"if (!({check("field" + Depth(index))})) throw new GesWireException(GesWireException.OutOfRange, Path(path, {literal}));");
            }

            var arguments = fields.ConvertAll(field => "field" + Depth(fields.IndexOf(field)));
            if (type.Open)
            {
                code.Line($"if ({support}.Added(fields, {keys}, out var added) is {{ }} refused) throw new GesWireException(GesWireException.TypeMismatch, Path(path, refused));");
                arguments.Add("added");
            }

            var kept = GesModelPlanner.Kept(fields);
            if (kept.Count == 0) code.Line($"return new {record}({carried}{string.Join(", ", arguments)});");
            else
            {
                // An optional field read as absent stays absent, though the constructor would take its sibling for null.
                code.Line($"var record = new {record}({carried}{string.Join(", ", arguments)});");
                foreach (var index in kept) code.Line($"record.{fields[index].Base} = field{Depth(index)};");
                code.Line("return record;");
            }
            code.Close();
            if (type.Kind == GesSchemaKind.Message) MessageValues(code, layout, type, fields, record, qualifier, support, lazy);
            if (type.Kind == GesSchemaKind.Messages) SetValues(code, layout, type, fields, record, qualifier, support, lazy);
            if (schema)
            {
                code.Blank();
                code.Line($"private static bool Decode{type.Name}(in GesValue value, out {record} result)");
                code.Open("{");
                if (source is not null) code.Line($"if (value.RecordSource is {source} source && Decode{type.Name}(source, out result)) return true;");
                code.Line(type.Packed is null ? "result = null!;" : "result = default;");
                code.Line($"var fields = {RecordFields(type, names)};");
                var conditions = new List<string> { "fields is null" };
                for (var index = 0; index < fields.Count; index++)
                {
                    conditions.Add("!" + Decode(fields[index].Value, type.Name, Inline(layout, fields, index, type.Name, qualifier, support, type.Name + "Defaults"), "out var field" + Depth(index), qualifier, support));
                    if (fits[index] is { } check) conditions.Add($"!({check("field" + Depth(index))})");
                }

                if (type.Open) conditions.Add($"{support}.Added(fields, {keys}, out var added) is not null");
                for (var index = 0; index < conditions.Count; index++)
                    code.Line((index == 0 ? "if (" : "    || ") + conditions[index] + (index == conditions.Count - 1 ? ") return false;" : ""));
                code.Line($"result = new {record}({string.Join(", ", arguments)});");
                foreach (var index in GesModelPlanner.Kept(fields)) code.Line($"result.{fields[index].Base} = field{Depth(index)};");
                code.Line("return true;");
                code.Close();
                if (source is not null) SourceDecoder(code, type, fields, record, source, qualifier, support);
            }

            foreach (var conversion in type.Conversions)
            {
                var paths = conversion.Paths.ConvertAll(path => "new[] { " + string.Join(", ", path.ConvertAll(segment => GesSchemaPlanner.Literal(segment, false))) + " }");
                code.Blank();
                code.Line($"private static readonly string[][] {type.Name}__From__{conversion.Source}__Paths = {{ {string.Join(", ", paths)} }};");
                code.Blank();
                code.Line($"internal static {record} {type.Name}__From__{conversion.Source}({layout.Type(conversion.Source).Space ?? qualifier}{conversion.Source} source)");
                code.Line($"    => Read{type.Name}(Select(Value(source, false), {GesSchemaPlanner.Literal(type.Declared, false)}, {names}, {type.Name}__From__{conversion.Source}__Paths), \"\");");
            }

            var conversions = new List<GesModelPlanValue>();
            foreach (var field in fields) Conversions(field.Value, conversions);
            foreach (var conversion in conversions)
                if (!conversion.Beside || emitted.Add(GesModelPlanner.ConversionName(type.Name, conversion))) Conversion(code, type.Name, qualifier, support, conversion, plain: true);
        }

        if (layout.Types.Exists(type => type.Conversions.Count > 0))
        {
            code.Blank();
            code.Line("// The taken fields of a projection's source along their paths; a path through an absent Record gives nothing.");
            code.Line("private static GesValue Select(in GesValue source, string name, string[] names, string[][] paths)");
            code.Open("{");
            code.Line("var values = new GesValue[paths.Length];");
            code.Line("for (var index = 0; index < paths.Length; index++)");
            code.Open("{");
            code.Line("var current = source;");
            code.Line("foreach (var segment in paths[index]) current = current.AsMap() is { } map && map.Get(segment) is { } next ? next : GesValue.GesNothing();");
            code.Line("values[index] = current;");
            code.Close();
            code.Line("return GesValue.GesRecord(name, names, values);");
            code.Close();
        }

        if (layout.Types.Exists(type => GesModelPlanner.Absentable(type, GesModelPlanner.Fields(type)).Count > 0))
        {
            code.Blank();
            code.Line("// A Record without its absent optional fields, as the host keeps a state; the values themselves when none is absent.");
            code.Line("private static GesValue Present(string name, string[] names, GesValue[] values, int[] absentable)");
            code.Open("{");
            code.Line("var absent = 0;");
            code.Line("foreach (var index in absentable)");
            code.Line($"    if ({Absent("values[index]", failures)}) absent++;");
            code.Line("if (absent == 0) return GesValue.GesRecord(name, names, values);");
            code.Line("var keys = new string[values.Length - absent];");
            code.Line("var kept = new GesValue[keys.Length];");
            code.Line("for (int index = 0, target = 0, next = 0; index < values.Length; index++)");
            code.Open("{");
            code.Line($"if (next < absentable.Length && absentable[next] == index && {Absent("values[absentable[next++]]", failures)}) continue;");
            code.Line("keys[target] = names[index];");
            code.Line("kept[target++] = values[index];");
            code.Close();
            code.Line("return GesValue.GesRecord(name, keys, kept);");
            code.Close();
        }

        code.Blank();
        code.Line("// The fields of a Record of the schema, or of a Map whose keys are all fields of it.");
        code.Line("private static GesValueMap? RecordFields(in GesValue value, string name, string[] names)");
        code.Open("{");
        code.Line("var fields = value.AsMap();");
        code.Line("if (fields is null) return null;");
        code.Line("if (value.CustomTypeName is { } type) return type == name ? fields : null;");
        code.Line($"return {support}.Known(fields, names) ? fields : null;");
        code.Close();
        code.Blank();
        if (layout.Types.Exists(type => type.Open))
        {
            code.Line("// The fields of a Record of an open schema, or of any Map: a field that the schema does not declare is an added one.");
            code.Line("private static GesValueMap? OpenFields(in GesValue value, string name) => value.CustomTypeName is { } type && type != name ? null : value.AsMap();");
            code.Blank();
            code.Line("// Whether a value names its schema or is a Map whose keys are all declared, which a union tries before added fields.");
            code.Line($"private static bool Declares(in GesValue value, string[] names) => value.CustomTypeName is not null || value.AsMap() is {{ }} fields && {support}.Known(fields, names);");
            code.Blank();
        }

        code.Line("private static string Path(string path, string field) => path.Length == 0 ? field : path + \".\" + field;");
        code.Blank();
        code.Line("// A value that does not convert: nothing where a value is required, or a value of another type.");
        code.Line($"private static GesWireException Failure(in GesValue value, string path) => new GesWireException({Absent("value", failures)} ? GesWireException.NothingValue : GesWireException.TypeMismatch, path);");
        code.Blank();
        code.Line("private static GesValue Required(GesValueMap fields, string name, string path) => fields.Get(name) ?? throw new GesWireException(GesWireException.MissingField, Path(path, name));");
        code.Blank();
        code.Line("private delegate T Reader<T>(in GesValue value, string path);");
        code.Blank();
        code.Line("// The elements of a List, each read at the list's path with `[]`.");
        code.Line("private static List<T> ReadList<T>(in GesValue value, string path, Reader<T> element)");
        code.Open("{");
        code.Line("if (value.ValueKind != GesBytecodeTypeKind.List) throw Failure(value, path);");
        code.Line("var items = value.AsList();");
        code.Line("var list = new List<T>(items.Length);");
        code.Line("var item = path + \"[]\";");
        code.Line("for (var index = 0; index < items.Length; index++) list.Add(element(items[index], item));");
        code.Line("return list;");
        code.Close();
        code.Blank();
        code.Line("private static T? ReadOptional<T>(in GesValue value, string path, Reader<T> read) where T : class => value.IsNothing ? null : read(value, path);");
        if (layout.Types.Exists(type => type.Kind != GesSchemaKind.Schema)) MessageHelpers(code, layout.Types.Exists(type => type.Tags.Count > 0));
        if (layout.Types.Exists(type => type.Packed is not null))
            code.Line("private static T? ReadOptionalValue<T>(in GesValue value, string path, Reader<T> read) where T : struct => value.IsNothing ? null : read(value, path);");
        code.Close();
    }

    // The call that gives the fields of a Record of the schema or of a Map of its fields, for an open schema of any fields.
    private static string RecordFields(GesModelType type, string names)
        => type.Open ? $"OpenFields(value, {GesSchemaPlanner.Literal(type.Declared, false)})" : $"RecordFields(value, {GesSchemaPlanner.Literal(type.Declared, false)}, {names})";

    // The catalog and constructor registry of the models, with an external value and a constructor per type.
    private static void Bindings(GesSchemaPlanner.Code code, GesModelLayout layout, string access, string qualifier, string support, GesComputedEmitter computed)
    {
        var ordered = GesModelPlanner.DependencyOrder(layout);
        code.Line("/// <summary>");
        code.Line("/// The model types for scripts as external types: pass one instance to the compiler as its catalog and to the host as its");
        code.Line("/// external-type registry. Each type has its fields and one constructor that takes every field by name; a value that does not");
        code.Line("/// convert, such as another unit or kind, constructs <c>nothing</c>. Types and constructors that this set does not declare");
        code.Line("/// resolve through the next catalog and registry.");
        code.Line("/// </summary>");
        code.Line($"{access} sealed class GesTypes : IGesExternalTypeCatalog, IGesExternalTypeRegistry");
        code.Open("{");
        var emitted = new HashSet<string>(System.StringComparer.Ordinal);
        code.Line($"private static readonly GesExternalTypeDefinition[] Own = {{ {string.Join(", ", ordered.ConvertAll(type => type.Name + "__Value.Declaration"))} }};");
        code.Line("private readonly IGesExternalTypeCatalog? _nextCatalog;");
        code.Line("private readonly IGesExternalTypeRegistry? _nextRegistry;");
        code.Line("private readonly List<GesExternalTypeDefinition> _types;");
        code.Blank();
        code.Line("/// <summary>Creates the set in front of another catalog and registry.</summary>");
        code.Line("/// <param name=\"nextCatalog\">The catalog that declares every other type, or null.</param>");
        code.Line("/// <param name=\"nextRegistry\">The registry that resolves every other constructor, or null.</param>");
        code.Line("/// <exception cref=\"ArgumentException\">The next catalog already declares a type of this set.</exception>");
        code.Line("public GesTypes(IGesExternalTypeCatalog? nextCatalog = null, IGesExternalTypeRegistry? nextRegistry = null)");
        code.Open("{");
        code.Line("_types = new List<GesExternalTypeDefinition>(Own);");
        code.Line("if (nextCatalog is not null)");
        code.Open("{");
        code.Line("foreach (var type in nextCatalog.Types)");
        code.Open("{");
        code.Line("foreach (var own in Own)");
        code.Line("    if (own.Name == type.Name) throw new global::System.ArgumentException(\"The type :\" + type.Name + \" is already declared.\", nameof(nextCatalog));");
        code.Line("_types.Add(type);");
        code.Close();
        code.Close();
        code.Blank();
        code.Line("_nextCatalog = nextCatalog;");
        code.Line("_nextRegistry = nextRegistry;");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Gets the declarations of the generated types, each after the types it holds, then those of the next catalog.</summary>");
        code.Line("public IReadOnlyList<GesExternalTypeDefinition> Types => _types;");
        code.Blank();
        code.Line("/// <summary>Resolves a generated type, or asks the next catalog.</summary>");
        code.Line("/// <param name=\"typeName\">The type name.</param>");
        code.Line("/// <returns>The declaration, or null.</returns>");
        code.Line("public GesExternalTypeDefinition? Resolve(string typeName)");
        code.Open("{");
        code.Line("foreach (var own in Own)");
        code.Line("    if (own.Name == typeName) return own;");
        code.Line("return _nextCatalog?.Resolve(typeName);");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Resolves the constructor of a generated type, or asks the next registry.</summary>");
        code.Line("/// <param name=\"reference\">The constructor reference.</param>");
        code.Line("/// <returns>The constructor, or null.</returns>");
        code.Line("public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference)");
        code.Open("{");
        code.Line("if (reference is null) throw new global::System.ArgumentNullException(nameof(reference));");
        foreach (var type in ordered) code.Line($"if (reference.SignatureId == {type.Name}__Value.Declaration.Constructors[0].SignatureId) return new {type.Name}__Constructor();");
        code.Line("return _nextRegistry?.Resolve(reference);");
        code.Close();
        foreach (var type in ordered)
        {
            var fields = GesModelPlanner.Fields(type);
            var name = (type.Space ?? qualifier) + type.Name;
            code.Blank();
            code.Line($"/// <summary>A <c>:{type.Name}</c> held by a script.</summary>");
            code.Line($"internal sealed class {type.Name}__Value : IGesExternalValue");
            code.Open("{");
            code.Line("/// <summary>The declaration that every value of the type shares.</summary>");
            code.Line("internal static readonly GesExternalTypeDefinition Declaration = new GesExternalTypeDefinition(");
            code.Line($"    {GesSchemaPlanner.Literal(type.Declared, false)},");
            var definitions = fields.ConvertAll(field => Definition(field.Field.Name, field.Value, "Field"));
            foreach (var field in type.Computed) definitions.Add(ComputedDefinition(field));
            code.Line($"    new[] {{ {string.Join(", ", definitions)}{(definitions.Count > 0 ? ", " : "")}new GesExternalTypeFieldDefinition(\"fields\", GesBytecodeTypeKind.Map) }},");
            code.Line($"    new[] {{ new GesExternalTypeConstructorDefinition({GesSchemaPlanner.Literal(type.Declared, false)}, new[] {{ new GesExternalTypeParameterDefinition(\"fields\", GesBytecodeTypeKind.Map) }}) }});");
            code.Blank();
            code.Line($"internal static readonly string[] Names = {{ {string.Join(", ", fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, false)))} }};");
            if (type.Open)
            {
                var declared = fields.ConvertAll(field => GesSchemaPlanner.Literal(field.Field.Name, false));
                foreach (var field in type.Computed) declared.Add(GesSchemaPlanner.Literal(field.Name, false));
                code.Line($"internal static readonly string[] Declared = {{ {string.Join(", ", declared)} }};");
            }

            code.Blank();
            code.Line($"internal {type.Name}__Value({name} record) => Record = record;");
            code.Blank();
            code.Line($"internal {name} Record {{ get; }}");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line("public GesExternalTypeDefinition Definition => Declaration;");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line("public GesValue? GetField(string fieldName) => fieldName switch");
            code.Open("{");
            foreach (var field in fields) code.Line($"{GesSchemaPlanner.Literal(field.Field.Name, false)} => {Encode(field.Value, type.Name, "Record." + field.Base, qualifier, support)},");
            foreach (var field in type.Computed)
                code.Line($"{GesSchemaPlanner.Literal(field.Name, false)} => {computed.HelperName}.ToGesValue({computed.ValueOf("Record", type.Name, field)}, "
                    + $"{UnitName(field.Kind == GesSchemaTypeKind.Quantity || field.IsSpatial ? field.Unit.ToTypeName() : "none")}),");
            code.Line(type.Open ? $"\"fields\" => {support}.WithAdded({support}.Fields(Names, this), Declared, Record.AddedFields)," : $"\"fields\" => {support}.Fields(Names, this),");
            code.Line("_ => null");
            code.Close("};");
            code.Close();
            code.Blank();
            code.Line($"/// <summary>Constructs a <c>:{type.Name}</c> from a Map or Record of its fields; an absent optional field may be left out.</summary>");
            code.Line($"private sealed class {type.Name}__Constructor : IGesExternalTypeConstructor");
            code.Open("{");
            Defaults(code, layout, fields, type.Name + "Defaults", type.Name, qualifier, support);
            code.Line("/// <inheritdoc />");
            code.Line($"public GesExternalTypeConstructorDefinition Definition => {type.Name}__Value.Declaration.Constructors[0];");
            code.Blank();
            code.Line("/// <inheritdoc />");
            code.Line("public void Invoke(GesExternalTypeConstructorCall call)");
            code.Open("{");
            code.Line("var fields = call.Arguments[0].AsMap();");
            // An open schema takes fields that it does not declare as added ones.
            var conditions = new List<string> { "fields is null", type.Open ? $"{support}.Added(fields, {type.Name}__Value.Declared, out var added) is not null" : $"!{support}.Known(fields, {type.Name}__Value.Names)" };
            for (var index = 0; index < fields.Count; index++)
                conditions.Add("!" + Decode(fields[index].Value, type.Name, Inline(layout, fields, index, type.Name, qualifier, support, type.Name + "Defaults"), "out var field" + Depth(index), qualifier, support));
            for (var index = 0; index < conditions.Count; index++)
                code.Line((index == 0 ? "if (" : "    || ") + conditions[index] + (index == conditions.Count - 1 ? ")" : ""));
            code.Open("{");
            code.Line("call.SetNothing();");
            code.Line("return;");
            code.Close();
            code.Blank();

            var created = $"new {name}({string.Join(", ", fields.ConvertAll(field => "field" + Depth(fields.IndexOf(field))))}{(!type.Open ? "" : fields.Count > 0 ? ", added" : "added")})";
            var kept = GesModelPlanner.Kept(fields);
            if (kept.Count == 0) code.Line($"call.SetExternalValue(new {type.Name}__Value({created}));");
            else
            {
                code.Line($"var record = {created};");
                foreach (var index in kept) code.Line($"record.{fields[index].Base} = field{Depth(index)};");
                code.Line($"call.SetExternalValue(new {type.Name}__Value(record));");
            }
            code.Close();
            code.Close();
            code.Blank();
            code.Line($"private static bool Decode{type.Name}(in GesValue value, out {name} result)");
            code.Open("{");
            if (type.Packed is not null)
            {
                // A packed record is a struct, whose FromExternalValue gives a nullable value.
                code.Line($"var decoded = {name}.FromExternalValue(value);");
                code.Line("result = decoded.GetValueOrDefault();");
                code.Line("return decoded.HasValue;");
            }
            else
            {
                code.Line($"result = {name}.FromExternalValue(value)!;");
                code.Line("return result is not null;");
            }
            code.Close();
            var conversions = new List<GesModelPlanValue>();
            foreach (var field in fields) Conversions(field.Value, conversions);
            foreach (var conversion in conversions)
                if (!conversion.Beside || emitted.Add(GesModelPlanner.ConversionName(type.Name, conversion))) Conversion(code, type.Name, qualifier, support, conversion);
        }

        code.Close();
    }

    // The tests that a converted value fits each field of a packed model, as its setter checks it, by index; null where every
    // value fits or the model is not packed.
    private static Func<string, string>?[] PackedFits(GesModelType type, List<GesModelPlanField> fields)
    {
        var fits = new Func<string, string>?[fields.Count];
        if (type.Packed is null) return fits;
        var bits = GesCSharpEmitter.PackedLayout(type.Packed, type.Packed.Type(type.Name));
        for (var index = 0; index < fields.Count; index++)
        {
            var encoding = bits[index].Field.Encoding;
            if (GesCSharpEmitter.PackedFits(encoding, "") is not null) fits[index] = value => GesCSharpEmitter.PackedFits(encoding, value)!;
        }

        return fits;
    }

    // The schema a model with values names as an IGesModel, which a resolver may answer (specs/HostRuntime.md#model-answers),
    // and the reader by which generic code reads the model back.
    private static void ModelIdentity(GesSchemaPlanner.Code code, string name)
    {
        code.Blank();
        code.Line($"/// <summary>The name of the schema <c>:{name}</c>, which a resolver that answers this model names.</summary>");
        code.Line($"public const string SchemaName = {GesSchemaPlanner.Literal(name, false)};");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("string IGesModel.SchemaName => SchemaName;");
        code.Blank();
        code.Line("/// <inheritdoc />");
        code.Line("ulong IGesModel.SchemaHash => SchemaHash;");
        ModelReader(code, name, "GesModelReader", "GesValue value", "FromGesValue(value)", "values of the schema");
    }

    // The one object by which generic code reads the model, since a C# 9 interface cannot require a static member. The
    // constants come as arguments, as the reader's inherited members would hide them in its own scope.
    private static void ModelReader(GesSchemaPlanner.Code code, string name, string reader, string parameter, string call, string what)
    {
        var constant = reader == "GesModelReader" ? "SchemaName" : "MessageName";
        code.Blank();
        code.Line($"/// <summary>Reads this model from {what} in generic code, which takes the reader as an argument.</summary>");
        code.Line($"public static readonly {reader}<{name}> ModelReader = new __ModelReader({constant}, SchemaHash);");
        code.Blank();
        code.Line($"private sealed class __ModelReader : {reader}<{name}>");
        code.Open("{");
        code.Line("internal __ModelReader(string name, ulong hash) : base(name, hash)");
        code.Open("{");
        code.Close();
        code.Blank();
        code.Line($"public override {name} Read({parameter}) => {call};");
        code.Close();
    }

    // The record as an internal store keeps it and a resolver answers it (specs/HostRuntime.md#handles).
    // Prints a model root as the document that its FromDocument reads back (specs/Schemas.md#model-documents).
    private static void ToDocument(GesSchemaPlanner.Code code, GesModelType type, string set, bool open = false)
    {
        code.Blank();
        code.Line($"/// <summary>Prints the record as GES document text with the header <c>:Schema(:{type.Declared})</c>, which <see cref=\"FromDocument\"/> reads back to an");
        code.Line("/// equal record: its stored fields in declared order, in the recommended layout of a checked document. Printing does no file I/O.</summary>");
        code.Line("/// <param name=\"format\">The layout options; the defaults when null.</param>");
        if (open) code.Line(SchemasParameter);
        code.Line("/// <returns>LF-terminated document text with the schema header first.</returns>");
        if (open) code.Line("/// <exception cref=\"ArgumentException\"><paramref name=\"schemas\"/> declares the schema differently than this file, or the set it prints with does not");
        if (open) code.Line("/// declare a field of <c>AddedFields</c>.</exception>");
        code.Line($"public string ToDocument(GesDocumentFormat? format = null{(open ? ", GesSchemaSet? schemas = null" : "")}) => GesSchemaDocument.Print({set}, ToStoredValue(), format);");
    }

    // The call that checks a schema set given to a reader or writer of a root.
    private static string Given(GesModelType type, string given) => $"{given}.Check(schemas, {GesSchemaPlanner.Literal(type.Lookup, false)}, SchemaHash)";

    private static void StoredValue(GesSchemaPlanner.Code code, string values)
    {
        code.Line("/// <summary>Converts the record into a plain GES Record of only its stored fields, at every depth, as an internal store keeps it:");
        code.Line("/// the value a resolver answers, a writable source commits or a store puts. The host computes the computed fields.</summary>");
        code.Line("/// <returns>The Record, without computed fields.</returns>");
        code.Line($"public GesValue ToStoredValue() => {values}.Value(this, true);");
    }

    private static void Conversion(GesSchemaPlanner.Code code, string owner, string qualifier, string support, GesModelPlanValue value, bool plain = false)
    {
        var name = Nested(value, qualifier, owner);
        var decoder = "Decode" + GesModelPlanner.ConversionName(owner, value);
        code.Blank();
        if (value.ClosedTag)
        {
            code.Line($"private static bool {decoder}(in GesValue value, out {name} result)");
            code.Open("{");
            code.Line("result = default;");
            code.Line($"if (!{support}.Tag(value, out var text)) return false;");
            code.Line("switch (text)");
            code.Open("{");
            foreach (var tag in value.Model.Tags) code.Line($"case {GesSchemaPlanner.Literal(tag, false)}: result = {name}.{GesSchemaPlanner.Pascal(tag)}; return true;");
            code.Line("default: return false;");
            code.Close();
            code.Close();
            return;
        }

        if (value.Kind == GesModelKind.Flags)
        {
            var names = $"{GesModelPlanner.ConversionName(owner, value)}Names";
            code.Line($"private static readonly string[] {names} = {{ {string.Join(", ", value.Model.Tags.ConvertAll(member => GesSchemaPlanner.Literal(member, false)))} }};");
            code.Blank();
            code.Line($"private static GesValue Value({name} value) => {support}.Flags({names}, (ulong)value);");
            code.Blank();
            code.Line($"private static bool {decoder}(in GesValue value, out {name} result)");
            code.Open("{");
            code.Line($"var valid = {support}.Flags(value, {names}, out var mask);");
            code.Line($"result = ({name})mask;");
            code.Line("return valid;");
            code.Close();
            return;
        }

        // A plain union that holds a record gives its stored value when `stored` is true.
        var stored = plain && value.HoldsSchema;
        code.Line($"private static GesValue Value({name} value{(stored ? ", bool stored = false" : "")}) => value switch");
        code.Open("{");
        foreach (var alternative in value.Alternatives)
            code.Line($"{name}.{alternative.Label} alternative => {Encode(alternative, owner, "alternative.Value", qualifier, support, plain: plain, stored: stored ? "stored" : null)},");
        code.Line("_ => GesValue.GesNothing()");
        code.Close("};");
        code.Blank();
        code.Line($"private static bool {decoder}(in GesValue value, out {name} result)");
        code.Open("{");
        // A Map that names no schema fits an open one with any fields, so another alternative that holds exactly its fields comes
        // before an open one that would take some of them as added fields.
        var opens = plain ? value.Alternatives.FindAll(alternative => alternative.Kind == GesModelKind.Schema && alternative.Model.Open) : [];
        for (var pass = 0; pass < (opens.Count > 0 && value.Alternatives.Count > 1 ? 2 : 1); pass++)
            for (var index = 0; index < value.Alternatives.Count; index++)
            {
                var alternative = value.Alternatives[index];
                var guarded = opens.Contains(alternative) && value.Alternatives.Count > 1;
                if (pass > 0 && !guarded) continue;
                var target = (pass > 0 ? "open" : "alternative") + Depth(index);
                code.Line($"if ({(guarded && pass == 0 ? $"Declares(value, {alternative.Model.Schema}Fields) && " : "")}{Decode(alternative, owner, "value", "out var " + target, qualifier, support)})");
                code.Open("{");
                code.Line($"result = new {name}.{alternative.Label}({target});");
                code.Line("return true;");
                code.Close();
                code.Blank();
            }

        code.Line("result = null!;");
        code.Line("return false;");
        code.Close();
    }

    // The conversions of a failure from its tag and its details, and of an optional value that may be one: only a plain nothing
    // is an absent value there.
    private static void FailureHelpers(GesSchemaPlanner.Code code)
    {
        code.Blank();
        code.Line("internal static GesValue Failure(GesValue tag, GesValue details = default) => tag.IsNothing ? tag : GesValue.Failure(tag.AsText(), details);");
        code.Blank();
        code.Line("internal static bool Failure<TTag>(in GesValue value, Decoder<TTag> tag, out TTag result)");
        code.Open("{");
        code.Line("result = default!;");
        code.Line("return value.FailureTag is { } reason && value.FailureDetails.IsNothing && tag(GesValue.GesTag(reason), out result);");
        code.Close();
        code.Blank();
        code.Line("internal static bool Failure<TTag, TDetails>(in GesValue value, Decoder<TTag> tag, Decoder<TDetails> details, out GesModelFailure<TTag, TDetails> result)");
        code.Open("{");
        code.Line("result = default;");
        code.Line("if (value.FailureTag is not { } reason || !tag(GesValue.GesTag(reason), out var name) || !details(value.FailureDetails, out var described)) return false;");
        code.Line("result = new GesModelFailure<TTag, TDetails>(name, described);");
        code.Line("return true;");
        code.Close();
        foreach (var (name, constraint) in new[] { ("OptionalValue", "struct"), ("OptionalObject", "class") })
        {
            code.Blank();
            code.Line($"internal static bool {name}OrFailure<T>(in GesValue value, Decoder<T> decode, out T? result) where T : {constraint}");
            code.Open("{");
            code.Line("result = null;");
            code.Line($"if ({Absent("value", true)}) return true;");
            code.Line("if (!decode(value, out var decoded)) return false;");
            code.Line("result = decoded;");
            code.Line("return true;");
            code.Close();
        }
    }

    private static void Helpers(GesSchemaPlanner.Code code)
    {
        code.Blank();
        code.Line("internal delegate bool Decoder<T>(in GesValue value, out T result);");
        code.Blank();
        code.Line("internal static GesValue Field(GesValueMap fields, string name) => fields.Get(name) ?? GesValue.GesNothing();");
        code.Blank();
        code.Line("internal static bool Known(GesValueMap fields, string[] names)");
        code.Open("{");
        code.Line("for (var index = 0; index < fields.Length; index++)");
        code.Line("    if (global::System.Array.IndexOf(names, fields.KeyAt(index)) < 0) return false;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static GesValue Fields(string[] names, IGesExternalValue value)");
        code.Open("{");
        code.Line("var values = new GesValue[names.Length];");
        code.Line("for (var index = 0; index < names.Length; index++) values[index] = value.GetField(names[index]) ?? GesValue.GesNothing();");
        code.Line("return GesValue.GesMap(names, values);");
        code.Close();
        code.Blank();
        code.Line("internal static GesValue Flags(string[] names, ulong mask)");
        code.Open("{");
        code.Line("var keys = new List<string>();");
        code.Line("for (var index = 0; index < names.Length; index++)");
        code.Line("    if ((mask >> index & 1) != 0) keys.Add(names[index]);");
        code.Line("var values = new GesValue[keys.Count];");
        code.Line("for (var index = 0; index < values.Length; index++) values[index] = GesValue.GesBoolean(true);");
        code.Line("return GesValue.GesMap(keys.ToArray(), values);");
        code.Close();
        code.Blank();
        code.Line("internal static bool Flags(in GesValue value, string[] names, out ulong result)");
        code.Open("{");
        code.Line("result = 0;");
        code.Line("if (value.ValueKind != GesBytecodeTypeKind.Map || value.CustomTypeName is not null || value.MaterializedMap() is not { } map) return false;");
        code.Line("for (var index = 0; index < map.Length; index++)");
        code.Open("{");
        code.Line("var member = global::System.Array.IndexOf(names, map.KeyAt(index));");
        code.Line("var set = map.ValueAt(index);");
        code.Line("if (member < 0 || set.ValueKind != GesBytecodeTypeKind.Boolean) return false;");
        code.Line("if (set.AsBoolean()) result |= 1UL << member;");
        code.Close();
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static GesValue Tag(string name)");
        code.Open("{");
        code.Line("try");
        code.Open("{");
        code.Line("return GesValue.GesTag(name);");
        code.Close();
        code.Line("catch (global::System.ArgumentException)");
        code.Open("{");
        code.Line("return GesValue.GesNothing();");
        code.Close();
        code.Close();
        foreach (var line in new[]
        {
            "internal static bool Tag(in GesValue value, out string result) => Read(value.ValueKind is GesBytecodeTypeKind.Tag or GesBytecodeTypeKind.Text, value.AsText(), out result);",
            "internal static bool Text(in GesValue value, out string result) => Read(value.ValueKind == GesBytecodeTypeKind.Text, value.AsText(), out result);",
            "internal static bool Bytes(in GesValue value, out byte[] result) => Read(value.ValueKind == GesBytecodeTypeKind.Bytes, value.AsBytes().ToArray(), out result);",
            "internal static bool Boolean(in GesValue value, out bool result) => Read(value.ValueKind == GesBytecodeTypeKind.Boolean, value.AsBoolean(), out result);",
            "internal static bool Percentage(in GesValue value, out double result) => Read(value.ValueKind == GesBytecodeTypeKind.Percentage, value.AsNumber(), out result);",
            "internal static bool Number(in GesValue value, GesQuantityUnit unit, out double result) => Read(value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && value.ValueUnit == unit, value.AsNumber(), out result);",
            "internal static bool Point(in GesValue value, GesQuantityUnit unit, out GesPoint result) => Read(GesPoint.FromValue(value, unit), out result);",
            "internal static bool Vector(in GesValue value, GesQuantityUnit unit, out GesVector result) => Read(GesVector.FromValue(value, unit), out result);",
        })
        {
            code.Blank();
            code.Line(line);
        }

        code.Blank();
        code.Line("internal static bool Integer(in GesValue value, GesQuantityUnit unit, out long result)");
        code.Open("{");
        code.Line("result = 0;");
        code.Line("if (value.ValueUnit != unit) return false;");
        code.Line("if (value.ValueKind == GesBytecodeTypeKind.Integer) result = value.AsInteger();");
        code.Line("else if (value.ValueKind == GesBytecodeTypeKind.Float && value.AsNumber() is var number && number >= -9.2233720368547758E18 && number < 9.2233720368547758E18 && global::System.Math.Floor(number) == number) result = (long)number;");
        code.Line("else return false;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static bool Read<T>(bool valid, T value, out T result)");
        code.Open("{");
        code.Line("result = valid ? value : default!;");
        code.Line("return valid;");
        code.Close();
        code.Blank();
        code.Line("internal static bool Read<T>(T? value, out T result) where T : struct");
        code.Open("{");
        code.Line("result = value.GetValueOrDefault();");
        code.Line("return value.HasValue;");
        code.Close();
        code.Blank();
        code.Line("internal static bool OptionalValue<T>(in GesValue value, Decoder<T> decode, out T? result) where T : struct");
        code.Open("{");
        code.Line("result = null;");
        code.Line("if (value.IsNothing) return true;");
        code.Line("if (!decode(value, out var decoded)) return false;");
        code.Line("result = decoded;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static bool OptionalObject<T>(in GesValue value, Decoder<T> decode, out T? result) where T : class");
        code.Open("{");
        code.Line("result = null;");
        code.Line("if (value.IsNothing) return true;");
        code.Line("if (!decode(value, out var decoded)) return false;");
        code.Line("result = decoded;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static bool List<T>(in GesValue value, Decoder<T> element, out List<T> result)");
        code.Open("{");
        code.Line("result = null!;");
        code.Line("if (value.ValueKind != GesBytecodeTypeKind.List) return false;");
        code.Line("var items = value.AsList();");
        code.Line("var list = new List<T>(items.Length);");
        code.Line("for (var index = 0; index < items.Length; index++)");
        code.Open("{");
        code.Line("if (!element(items[index], out var item)) return false;");
        code.Line("list.Add(item);");
        code.Close();
        code.Blank();
        code.Line("result = list;");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static GesValue List<T>(List<T> list, Func<T, GesValue> element)");
        code.Open("{");
        code.Line("var items = new GesValue[list.Count];");
        code.Line("for (var index = 0; index < items.Length; index++) items[index] = element(list[index]);");
        code.Line("return GesValue.GesList(items);");
        code.Close();
        code.Blank();
        code.Line("internal static bool Dice(in GesValue value, out List<int> result)");
        code.Open("{");
        code.Line("result = null!;");
        code.Line("if (value.ValueKind != GesBytecodeTypeKind.Dice) return false;");
        code.Line("result = new List<int>(value.AsDice());");
        code.Line("return true;");
        code.Close();
        code.Blank();
        code.Line("internal static GesValue Dice(List<int> rolls)");
        code.Open("{");
        code.Line("foreach (var roll in rolls)");
        code.Line("    if (roll <= 0) return GesValue.GesNothing();");
        code.Line("return GesValue.GesDice(rolls.ToArray());");
        code.Close();
    }
}
