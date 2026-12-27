// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// The language-neutral model layout: every schema reached from the model roots, described without binding, since a model
// type is a plain value that is never encoded. Model emitters read only this, and its JSON form is compared between ports.
internal sealed class GesModelLayout
{
    internal const int Version = 1;

    internal GesModelLayout(List<string> roots, List<GesModelType> types)
    {
        Roots = roots;
        Types = types;
    }

    // The handle types the types reach, ordered by name, each with the root of a type with a part.
    internal List<GesModelHandle> Handles { get; } = [];

    internal List<string> Roots { get; }

    internal List<GesModelType> Types { get; }

    // The schema sources, with their file names only, which generated code that reads documents embeds.
    internal List<GesSchemaSource> Sources { get; } = [];

    // Whether the sources are GES's own schemas, whose embedded copies generated code parses as such.
    internal bool Builtin { get; set; }

    // The schemas whose fields reached types take unchanged with `with`, directly or through each other, by name.
    internal List<GesModelProtocol> Protocols { get; } = [];

    internal GesModelType Type(string name) => Types.Find(type => type.Name == name) ?? throw new InvalidOperationException($"Type '{name}' is not in the model.");

    // The suffix of the generated message type names, which a set's members, named as declared, take for their types.
    internal string MessageSuffix { get; set; } = "";

    internal string MemberType(string member) => member + MessageSuffix;

    // The named tag sets that another generation's namespace declares for this one, which it references there, and the index
    // of that generation among the used ones by name.
    internal HashSet<string> SharedTagSets { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, int> TagSetGroups { get; } = new(StringComparer.Ordinal);

    // The named unions that fields, List elements and Map values hold by name, each as a field of that name, by name.
    internal SortedDictionary<string, GesModelField> Unions { get; } = new(StringComparer.Ordinal);

    // The named unions that another generation's namespace declares for this one, which it references there, and the index of
    // that generation among the used ones by name.
    internal HashSet<string> SharedUnions { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, int> UnionGroups { get; } = new(StringComparer.Ordinal);

    // The namespaces of the models this generation uses (`--use-models`) in their order, or null.
    internal List<string>? UsedModels { get; set; }

    // The named types of one alternative that the layout names (`named` of a value, a handle's id or part, or another named
    // type's definition), each with the type it stands for as its declaration writes it, by name.
    internal SortedDictionary<string, GesModelField> NamedTypes { get; } = new(StringComparer.Ordinal);
}

internal sealed class GesModelType
{
    // The generated type name, which a message takes with the message suffix, and the declared name, which GES messages,
    // records, documents and the layout keep.
    internal string Name = "";
    internal string Declared = "";
    internal ulong Hash;

    // A schema, a message reached by a model set or a model set; the name a schema set looks it up by.
    internal GesSchemaKind Kind = GesSchemaKind.Schema;
    internal string Lookup = "";

    // The tags of a message and the members of a set, in declared order.
    internal List<string> Tags = [];
    internal List<string> Members = [];
    internal List<GesModelField> Fields = [];
    internal List<GesLayoutConstant> Constants = [];

    // Whether the schema is `open`, so that its model keeps the fields that other sources add (specs/Schemas.md#added-fields).
    internal bool Open;

    // The schemas it takes unchanged with `with`, whose protocols or interfaces it adopts, in declared order.
    internal List<string> Takes = [];

    // The fields written `computed by`, which models derive from their other fields.
    internal GesResolvedComputed[] Computed = [];

    // The rule tests of the filtered projections that select from this type, one Boolean per projection in declared order,
    // which models derive like computed fields (specs/Schemas.md#filtered-projections).
    internal GesResolvedComputed[] Matches = [];

    // The computed fields and rule tests together, which the helper library serves.
    internal GesResolvedComputed[] Derived => Matches.Length == 0 ? Computed : [.. Computed, .. Matches];

    // The wire layout of a packed schema, whose fields' encodings place them in its word; null for other types.
    internal GesSchemaLayout? Packed;

    // The conversions of a projection from the schemas it narrows that the layout holds, nearest first.
    internal List<GesModelConversion> Conversions = [];

    // Whether another generation's namespace declares the type for this one, the index of that generation among the used
    // ones, and that namespace as the emitter writes a reference to it, such as `global::Model.` or `Model.`; null for a type
    // this generation declares.
    internal bool Shared;
    internal int Group;
    internal string? Space;
}

// A projection's conversion from one schema it narrows: per taken field, the field names of its path within that schema.
internal sealed class GesModelConversion
{
    internal string Source = "";
    internal List<List<string>> Paths = [];
}

// A schema that types take with `with`: generated as a protocol (Swift) or interface (C#) with read-only properties. It
// refines the protocols of the schemas it takes unchanged and requires its other fields whose type is shared by name, as
// every field's type is except a union, Flags and a closed Tag written in place, which generated code declares per field.
// A handle type: its identity's form, which a model type `<Name>Handle` checks, and the state schema, a type of the layout.
internal sealed class GesModelHandle
{
    internal string Name = "";
    internal ulong Hash;
    internal string State = "";
    internal GesHandleVersionKind Version;

    // The id of a type without a part, or the part and the root's name of a type with one. A type with a root and without a
    // part has its root's id as its own and builds like a type without a root; PartlessRoot names its root. A keyed type with a
    // part holds its root without a version and its own version; an attached one carries its root's.
    internal GesHandleKey Id;
    internal string? Root;
    internal GesHandleKey Part;
    internal string? PartlessRoot;
    internal bool Keyed;

    // The named type the id or part is written as (a part-less type's is its root's id), as a field's `named`; empty for one
    // written in place.
    internal string Named = "";

    // The projections of the state that the layout holds, by name.
    internal List<string> Projections = [];

    // Whether another generation's namespace declares the handle's model type, the index of that generation among the used
    // ones, and that namespace as a reference prefix.
    internal bool Shared;
    internal int Group;
    internal string? Space;

    internal bool HasPart => Root is not null;

    // Whether the type is keyed by its root and has a part, so that it holds its own version beside its root.
    internal bool IsKeyed => Keyed && HasPart;

    // The key that equality compares after the root's id of a type with a part: its part; the id for any other.
    internal GesHandleKey Key => HasPart ? Part : Id;

    // The form of an id of several values that a type without a part holds as its canonical text; null for any other type.
    internal GesModelIdValues? IdValues;

    internal static GesModelHandle Of(GesHandleType handle)
    {
        return new GesModelHandle
        {
            Name = handle.Name,
            Hash = handle.Hash,
            State = handle.StateName,
            Version = handle.Version,
            Id = handle.Id ?? default,
            Root = handle.Part is null ? null : handle.Root?.Name,
            Part = handle.Part ?? default,
            PartlessRoot = handle.Part is null ? handle.Root?.Name : null,
            Keyed = handle.IsKeyed,
            Named = handle.KeyNamed,
            IdValues = handle.Part is null && handle.IdForm is { } form ? GesModelIdValues.Of(handle, form) : null
        };
    }
}

// An id of several values (specs/Schemas.md#ids-of-several-values): the type that declares it, a part-less type's root, whose
// runtime type generated code converts with, and the element of a set or the name of a record.
internal sealed class GesModelIdValues
{
    internal string Declarer = "";
    internal string Record = "";
    // The smallest generation layout of the declaring type, from which generated TypeScript binds it.
    internal string Layout = "";
    internal GesSchemaNodeKind Element;
    internal GesSchemaTypeKind ElementType;
    internal GesQuantityUnit Unit;

    internal bool IsSet => Record.Length == 0;

    // A quoted canonical text for the documentation, such as `'["north"]'`.
    internal string Example => !IsSet ? "'{...}'" : Element switch
    {
        GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag => "'[\"north\"]'",
        GesSchemaNodeKind.Integer => "'[7]'",
        _ => "'[1.5]'"
    };

    internal static GesModelIdValues Of(GesHandleType handle, GesIdForm form)
    {
        var declarer = handle;
        while (declarer.Root is { } root) declarer = root;
        var values = new GesModelIdValues { Declarer = declarer.Name, Record = form.RecordName, Layout = GesSchemaLayoutBuilder.IdLayout(handle, form) };
        if (form.IsSet)
        {
            ref readonly var element = ref form.Nodes[1];
            values.Element = element.Kind;
            values.ElementType = element.ValueKind;
            values.Unit = element.Unit;
        }

        return values;
    }
}

internal sealed class GesModelProtocol
{
    internal string Name = "";
    internal bool Abstract;
    internal List<string> Takes = [];
    internal List<GesModelField> Fields = [];

    // Whether another generation's namespace declares the protocol, the index of that generation among the used ones, and that
    // namespace as a reference prefix.
    internal bool Shared;
    internal int Group;
    internal string? Space;
}

internal sealed class GesModelField
{
    internal string Name = "";
    internal string Path = "";
    internal bool Optional;
    internal bool Key;
    internal GesLayoutDefault? Default;
    internal GesModelValue Value = new();

    // Whether a message argument is written without a label, so that its message carries the label `_`.
    internal bool Unlabeled;

    // Whether the member takes the suffix Value because a schema lends the field with `with` and the field is named like that
    // schema or one that takes it, so that the interface or protocol and every type taking it name it alike.
    internal bool Renamed;
}

internal enum GesModelKind
{
    Boolean,
    Number,
    Tag,
    Text,
    Bytes,
    List,
    Dice,
    Point,
    Vector,
    Schema,
    Union,
    Nothing,
    Flags,
    Box,
    Poly,
    Disc,

    // Free data: a Map of any values, and a List without an element type, whose elements are any values.
    Map,
    Values,

    // A handle, and a Map from handles of one type to values, whose value is its Element.
    Handle,
    HandleMap,

    // Values only documents describe (specs/Schemas.md#dependent-fields): a type value, a handler, a handler set, and a value
    // whose type another field decides, held as data.
    TypeValue,
    Handler,
    HandlerSet,
    Dependent,

    // A date and time value (specs/Schemas.md#date-and-time), whose type is in Temporal.
    Temporal,

    // A failure (specs/Schemas.md#failures), whose Alternatives are its tag and, where the type names them, its details.
    Failure
}

internal sealed class GesModelValue
{
    internal GesModelKind Kind;

    // What a dependent field depends on, as a reader writes it after the type: ` path in source`, ` in actions`, ` of @Drone`;
    // the whole type of a dependent value: `type at path`.
    internal string Constraint = "";

    // Numbers: Number, Quantity or Percentage, the unit and the documented limits as canonical decimals or parameter names.
    internal string Type = "";
    internal string Unit = "none";
    internal bool Integer;
    internal bool Wrapping;
    internal string? Lower;
    internal string? Upper;
    internal string? Step;

    // A date and time value: its type, the counts of `between`, and the form of a Duration.
    internal GesSchemaTypeKind Temporal;
    internal long? TemporalLower;
    internal long? TemporalUpper;
    internal GesSchemaDurationForm DurationForm;

    // A closed tag set, empty for any tag, or the members of Flags; the documented maximum of a Tag, Text, List or Dice.
    internal List<string> Tags = [];
    internal string TagSet = "";

    // Whether a schema value's schema is `open`.
    internal bool Open;

    // The named union a union is, written by name; empty for one written in place.
    internal string Union = "";

    // The named type of one alternative the value was written as, or empty.
    internal string Named = "";
    internal long? Max;

    // A Text written `untrimmed` (specs/Schemas.md#untrimmed-text).
    internal bool Untrimmed;

    // A List of exactly Max elements.
    internal bool Fixed;
    internal GesModelField? Element;

    // The depth of a recursive List, 0 for every other List.
    internal int Depth;

    // The axes a Point or Vector declares, empty without an axis block; union alternatives; a schema reference.
    internal List<string> Axes = [];
    internal List<GesModelField> Alternatives = [];
    internal string Schema = "";

    // Whether the schema is packed, so that its type is a value type over one word.
    internal bool Packed;

    // The handle type of a handle or a handle Map's key, and whether a handle carries its version.
    internal string Handle = "";
    internal bool Versioned;

    // The namespace, as a reference prefix, of the schema, handle type, named tag set or named union this value names where
    // another generation declares it; null where this generation does.
    internal string? Space;
}

internal static class GesModelLayoutBuilder
{
    // The suffix names the message types; generation checks that no two types share a generated name, while the
    // language-neutral layout lists a message beside a schema of its name.
    internal static GesModelLayout Build(GesSchemaSet set, IReadOnlyList<string> roots, string messageSuffix = "", bool checkNames = true)
    {
        if (roots.Count == 0) throw new GesGeneratorException(GesGeneratorException.Usage, "Specify at least one root.");
        var reached = new SortedDictionary<string, GesSchema>(GesText.ScalarComparer);
        var handles = new SortedDictionary<string, GesHandleType>(GesText.ScalarComparer);
        var rootNames = new List<string>();
        foreach (var root in roots)
        {
            var schema = set.Schema(root);
            if (rootNames.Contains(schema.Name)) continue;
            if (schema.Kind == GesSchemaKind.Message) throw new GesGeneratorException(GesGeneratorException.Usage, $"The model root '{root}' is a message; a model root is a schema or message set.");
            if (schema.IsAbstract) throw new GesGeneratorException(GesGeneratorException.Usage, $"The model root '{root}' is abstract; only its protocol is generated, where a model takes it.");
            rootNames.Add(schema.Name);
            Reach(schema, reached, handles, messageSuffix);
        }

        if (checkNames) CheckNames(reached.Values, messageSuffix);

        // A model root that is the state of a handle type with a Text id of its own reaches that type, whose store holds it.
        foreach (var handle in set.HandleTypes)
            if (handle.Root is null && handle.HasState && handle.Id is { IsText: true } && rootNames.Contains(handle.StateName)
                && reached.TryGetValue(handle.StateName, out var state) && state.Declaration == handle.Resolved.State)
                Reach(handle, handles);

        var types = new List<GesModelType>();
        var unions = new SortedDictionary<string, GesModelField>(GesText.ScalarComparer);
        foreach (var schema in reached.Values)
        {
            var type = new GesModelType
            {
                Name = GesSchemaLayoutBuilder.TypeName(schema, messageSuffix),
                Declared = schema.Name,
                Hash = schema.Hash,
                Kind = schema.Kind,
                Lookup = set.RootName(schema),
                Open = schema.IsOpen,
                Constants = GesLayoutConstant.Of(schema),
                Computed = schema.Declaration.Computed,
                Matches = Matches(set, schema.Declaration),
            };
            if (schema.PackedWidth > 0) type.Packed = GesSchemaLayoutBuilder.Build(set, [set.RootName(schema)], new GesSchemaParameters());
            foreach (var info in schema.Fields)
            {
                var field = Field(info.Name, info.Name, info.Alternatives);
                Unions(info.Alternatives, unions);
                field.Optional = info.IsOptional;
                field.Key = info.IsKey;
                field.Unlabeled = schema.Kind != GesSchemaKind.Schema && info.IsUnlabeled;
                field.Default = GesLayoutDefault.Of(info);
                type.Fields.Add(field);
            }

            foreach (var take in schema.Takes)
                if (take.IsUnchanged) type.Takes.Add(take.Schema.Name);
            if (schema.Kind == GesSchemaKind.Message) type.Tags.AddRange(schema.Tags);
            foreach (var member in schema.Members) type.Members.Add(member.Name);
            Conversions(schema.Declaration, reached, type.Conversions);
            types.Add(type);
        }

        var layout = new GesModelLayout(rootNames, types) { MessageSuffix = messageSuffix };
        foreach (var (name, union) in unions) layout.Unions.Add(name, union);
        foreach (var handle in handles.Values)
        {
            var model = GesModelHandle.Of(handle);
            foreach (var projection in handle.Projections)
                if (reached.TryGetValue(projection.Name, out var held) && held.Declaration == projection.Declaration) model.Projections.Add(projection.Name);
            layout.Handles.Add(model);
        }

        foreach (var source in set.Sources) layout.Sources.Add(new GesSchemaSource(source.Name.Substring(source.Name.LastIndexOfAny(['/', '\\']) + 1), source.Text));
        layout.Builtin = set.Builtin;
        var protocols = new SortedDictionary<string, GesSchema>(GesText.ScalarComparer);
        foreach (var schema in reached.Values) Protocols(schema, protocols);
        foreach (var schema in protocols.Values)
        {
            var protocol = new GesModelProtocol { Name = schema.Name, Abstract = schema.IsAbstract };
            var inherited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var take in schema.Takes)
            {
                if (!take.IsUnchanged) continue;
                protocol.Takes.Add(take.Schema.Name);
                foreach (var field in take.Schema.Fields) inherited.Add(field.Name);
            }

            foreach (var info in schema.Fields)
            {
                if (inherited.Contains(info.Name)) continue;
                var field = Field(info.Name, info.Name, info.Alternatives);
                field.Optional = info.IsOptional;
                field.Key = info.IsKey;
                if (Shared(field.Value)) protocol.Fields.Add(field);
            }

            layout.Protocols.Add(protocol);
        }

        RenameLent(layout);
        NamedTypes(set, layout);
        return layout;
    }

    // Collects the named types the layout names, through the definitions of those it finds, so that every name of a value
    // resolves in the layout, also one that only a handle's id names.
    private static void NamedTypes(GesSchemaSet set, GesModelLayout layout)
    {
        var pending = new List<string>();
        foreach (var type in layout.Types)
            foreach (var field in type.Fields) Names(field.Value, pending);
        foreach (var protocol in layout.Protocols)
            foreach (var field in protocol.Fields) Names(field.Value, pending);
        foreach (var handle in layout.Handles)
            if (handle.Named.Length > 0) pending.Add(handle.Named);
        while (pending.Count > 0)
        {
            var name = pending[pending.Count - 1];
            pending.RemoveAt(pending.Count - 1);
            if (layout.NamedTypes.ContainsKey(name) || set.NamedType(name) is not { } definition) continue;
            var field = Field(name, "", new GesReadOnlyArray<GesSchemaType>([definition]));
            layout.NamedTypes.Add(name, field);
            Names(field.Value, pending);
        }
    }

    private static void Names(GesModelValue value, List<string> names)
    {
        if (value.Named.Length > 0) names.Add(value.Named);
        if (value.Element is { } element) Names(element.Value, names);
        foreach (var alternative in value.Alternatives) Names(alternative.Value, names);
    }

    // The named unions that alternatives hold by name, also as a List element or Map value, each laid out once.
    private static void Unions(GesReadOnlyArray<GesSchemaType> alternatives, SortedDictionary<string, GesModelField> unions)
    {
        // A union that leaves one alternative besides Nothing is a nullable value of it, with no type of its own.
        var present = 0;
        foreach (var alternative in alternatives)
            if (alternative.Kind != GesSchemaTypeKind.Nothing) present++;
        if (present > 1 && alternatives[0].Union is { Length: > 0 } name && !unions.ContainsKey(name)) unions.Add(name, Field(name, name, alternatives));
        foreach (var alternative in alternatives) Unions(alternative.Element, unions);
    }

    // The rule tests of the set's filtered projections whose immediate source is the declaration.
    private static GesResolvedComputed[] Matches(GesSchemaSet set, GesResolvedDeclaration source)
    {
        var matches = new List<GesResolvedComputed>();
        foreach (var schema in set.Schemas)
        {
            if (schema.Declaration.Source != source || schema.Declaration.Filter is not { } filter) continue;
            matches.Add(new GesResolvedComputed
            {
                Name = "matches" + schema.Name,
                Projection = schema.Name,
                Kind = GesSchemaTypeKind.Boolean,
                Expression = filter.Expression,
                Offset = filter.Offset,
                Scope = filter.Scope,
                Syntax = filter.Syntax
            });
        }

        return matches.ToArray();
    }

    // A projection converts from its source and every schema below it that the layout holds. Each path starts in the nearest
    // source; a source that is itself a projection replaces a path's first field by that field's path one level down.
    private static void Conversions(GesResolvedDeclaration projection, SortedDictionary<string, GesSchema> reached, List<GesModelConversion> conversions)
    {
        if (projection.Source is not { } source) return;
        var paths = new List<List<string>>();
        foreach (var path in projection.Paths) paths.Add(new List<string>(Array.ConvertAll(path, field => field.Name)));
        while (true)
        {
            if (reached.TryGetValue(source.Name, out var held) && held.Declaration == source)
                conversions.Add(new GesModelConversion { Source = source.Name, Paths = paths.ConvertAll(path => new List<string>(path)) });
            if (source.Source is not { } next) return;
            foreach (var path in paths)
            {
                var below = source.Paths[Array.FindIndex(source.Fields, field => field.Name == path[0])];
                path.RemoveAt(0);
                path.InsertRange(0, Array.ConvertAll(below, field => field.Name));
            }

            source = next;
        }
    }

    // The models that wire code generated with `--models` converts to. Each model group is generated with `--model` like any
    // other, and those groups whose roots reach a wire type lie in the models' namespace: their types, laid out as the group's
    // generation lays them out, may not share a name there. A group that reaches no wire type is not part of that namespace,
    // so its types count for nothing, even where they share a name with a model the wire code converts to.
    internal static GesModelLayout? Converted(GesSchemaSet set, GesSchemaLayout wire, string messageSuffix)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in wire.Types) wanted.Add(type.Lookup);
        var groups = new List<string>();
        foreach (var schema in set.Schemas)
            if (schema.ModelGroup is { } group && !groups.Contains(group)) groups.Add(group);
        var types = new SortedDictionary<string, GesModelType>(GesText.ScalarComparer);
        var protocols = new SortedDictionary<string, GesModelProtocol>(GesText.ScalarComparer);
        var handles = new SortedDictionary<string, GesModelHandle>(GesText.ScalarComparer);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var unions = new SortedDictionary<string, GesModelField>(GesText.ScalarComparer);
        foreach (var group in groups)
        {
            var roots = GesSchemaGenerator.ModelRoots(set, group);
            var seen = new HashSet<GesSchema>();
            foreach (var root in roots) Collect(set.Schema(root), seen);

            var converts = false;
            foreach (var schema in seen) converts |= wanted.Contains(set.RootName(schema));
            if (!converts) continue;
            var layout = Build(set, roots, messageSuffix);
            foreach (var type in layout.Types)
            {
                if (types.TryGetValue(type.Name, out var known))
                {
                    // One schema in several groups is one model type; two schemas of one name are two.
                    if (known.Lookup == type.Lookup) continue;
                    throw new GesGeneratorException(
                        GesGeneratorException.NameCollision,
                        $"The wire code converts to the models of the groups '{owners[known.Name]}' and '{group}', whose model types of {Describe(set, known)} and {Describe(set, type)} "
                        + $"are both named '{type.Name}' in the models' namespace; generate the wire roots that reach each group separately, each with the namespace of that group's models in --models"
                        + (known.Kind == GesSchemaKind.Message || type.Kind == GesSchemaKind.Message ? ", or give the message types a suffix with --message-suffix." : "."));
                }

                types.Add(type.Name, type);
                owners.Add(type.Name, group);
            }

            foreach (var protocol in layout.Protocols)
                if (!protocols.ContainsKey(protocol.Name)) protocols.Add(protocol.Name, protocol);
            foreach (var handle in layout.Handles)
                if (!handles.ContainsKey(handle.Name)) handles.Add(handle.Name, handle);
            foreach (var (name, union) in layout.Unions) unions.TryAdd(name, union);
        }

        if (types.Count == 0) return null;
        var converted = new GesModelLayout([], [.. types.Values]) { MessageSuffix = messageSuffix };
        converted.Protocols.AddRange(protocols.Values);
        converted.Handles.AddRange(handles.Values);
        foreach (var (name, union) in unions) converted.Unions.Add(name, union);
        return converted;
    }

    // Marks what other model generations of the module declare for this one (`--use-models`): the schemas, protocols, handle
    // types and named tag sets that a used generation's layout holds exactly alike, apart from this generation's roots, as long
    // as everything they name is shared too. A part comes from the first generation that holds it. Messages and sets stay with
    // their generation.
    internal static void Share(GesModelLayout layout, List<GesModelLayout> others)
    {
        for (var group = 0; group < others.Count; group++)
        {
            var other = others[group];
            var types = new Dictionary<string, GesModelType>(StringComparer.Ordinal);
            foreach (var type in other.Types)
                if (type.Kind == GesSchemaKind.Schema) types[type.Name] = type;
            foreach (var type in layout.Types)
                if (!type.Shared && type.Kind == GesSchemaKind.Schema && !layout.Roots.Contains(type.Declared) && types.TryGetValue(type.Name, out var held) && held.Lookup == type.Lookup
                    && GesModelLayoutJson.Signature(held) == GesModelLayoutJson.Signature(type))
                    (type.Shared, type.Group) = (true, group);
            foreach (var protocol in layout.Protocols)
                if (!protocol.Shared && other.Protocols.Find(candidate => candidate.Name == protocol.Name) is { } held && GesModelLayoutJson.Signature(held) == GesModelLayoutJson.Signature(protocol))
                    (protocol.Shared, protocol.Group) = (true, group);
            foreach (var handle in layout.Handles)
                if (!handle.Shared && other.Handles.Find(candidate => candidate.Name == handle.Name) is { } held && GesModelLayoutJson.Signature(held) == GesModelLayoutJson.Signature(handle))
                    (handle.Shared, handle.Group) = (true, group);
            var otherSets = GesModelPlanner.TagSets(other);
            foreach (var (name, tags) in GesModelPlanner.TagSets(layout))
                if (!layout.SharedTagSets.Contains(name) && otherSets.Exists(candidate => candidate.Name == name && candidate.Tags.SequenceEqual(tags)))
                {
                    layout.SharedTagSets.Add(name);
                    layout.TagSetGroups[name] = group;
                }
            foreach (var (name, union) in layout.Unions)
                if (!layout.SharedUnions.Contains(name) && other.Unions.TryGetValue(name, out var held) && GesModelLayoutJson.Signature(held) == GesModelLayoutJson.Signature(union))
                {
                    layout.SharedUnions.Add(name);
                    layout.UnionGroups[name] = group;
                }
        }

        // What a shared declaration names must be shared too, so that it is the type the other generation's declaration names.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var type in layout.Types)
            {
                if (!type.Shared) continue;
                var shared = type.Fields.TrueForAll(field => Shared(layout, field.Value))
                    && type.Takes.TrueForAll(name => layout.Protocols.Find(protocol => protocol.Name == name)?.Shared != false)
                    && layout.Protocols.Find(protocol => protocol.Name == type.Name)?.Shared != false
                    && type.Conversions.TrueForAll(conversion => layout.Type(conversion.Source).Shared);
                if (shared) continue;
                type.Shared = false;
                changed = true;
            }

            foreach (var protocol in layout.Protocols)
            {
                if (!protocol.Shared) continue;
                var shared = protocol.Fields.TrueForAll(field => Shared(layout, field.Value))
                    && protocol.Takes.TrueForAll(name => layout.Protocols.Find(candidate => candidate.Name == name)?.Shared != false);
                if (shared) continue;
                protocol.Shared = false;
                changed = true;
            }

            foreach (var handle in layout.Handles)
            {
                if (!handle.Shared || handle.Root is not { } root || layout.Handles.Find(candidate => candidate.Name == root)?.Shared != false) continue;
                handle.Shared = false;
                changed = true;
            }

            foreach (var (name, union) in layout.Unions)
            {
                if (!layout.SharedUnions.Contains(name) || union.Value.Alternatives.TrueForAll(alternative => Shared(layout, alternative.Value))) continue;
                layout.SharedUnions.Remove(name);
                changed = true;
            }
        }
    }

    private static bool Shared(GesModelLayout layout, GesModelValue value) => value.Kind switch
    {
        GesModelKind.Schema => layout.Type(value.Schema).Shared,
        GesModelKind.Handle => layout.Handles.Find(handle => handle.Name == value.Handle)?.Shared != false,
        GesModelKind.HandleMap => layout.Handles.Find(handle => handle.Name == value.Handle)?.Shared != false && Shared(layout, value.Element!.Value),
        GesModelKind.Tag => value.TagSet.Length == 0 || layout.SharedTagSets.Contains(value.TagSet),
        GesModelKind.List => Shared(layout, value.Element!.Value),
        GesModelKind.Failure => value.Alternatives.TrueForAll(part => Shared(layout, part.Value)),
        GesModelKind.Union => (value.Union.Length == 0 || layout.SharedUnions.Contains(value.Union)) && value.Alternatives.TrueForAll(alternative => Shared(layout, alternative.Value)),
        _ => true
    };

    // Writes where a reference names a shared declaration: `spaces` are the used generations' namespaces as the emitter
    // prefixes a type name with them.
    internal static void Qualify(GesModelLayout layout, List<string> spaces)
    {
        foreach (var type in layout.Types)
        {
            if (type.Shared) type.Space = spaces[type.Group];
            foreach (var field in type.Fields) Qualify(layout, field.Value, spaces);
        }

        foreach (var protocol in layout.Protocols)
        {
            if (protocol.Shared) protocol.Space = spaces[protocol.Group];
            foreach (var field in protocol.Fields) Qualify(layout, field.Value, spaces);
        }

        foreach (var handle in layout.Handles)
            if (handle.Shared) handle.Space = spaces[handle.Group];
    }

    private static void Qualify(GesModelLayout layout, GesModelValue value, List<string> spaces)
    {
        var group = value.Kind switch
        {
            GesModelKind.Schema => layout.Type(value.Schema) is { Shared: true } type ? type.Group : -1,
            GesModelKind.Handle or GesModelKind.HandleMap => layout.Handles.Find(handle => handle.Name == value.Handle) is { Shared: true } handle ? handle.Group : -1,
            GesModelKind.Tag => layout.SharedTagSets.Contains(value.TagSet) ? layout.TagSetGroups[value.TagSet] : -1,
            GesModelKind.Union => layout.SharedUnions.Contains(value.Union) ? layout.UnionGroups[value.Union] : -1,
            _ => -1
        };
        if (group >= 0) value.Space = spaces[group];
        if (value.Element is { } element) Qualify(layout, element.Value, spaces);
        foreach (var alternative in value.Alternatives) Qualify(layout, alternative.Value, spaces);
    }

    // Every schema that a model of the schema names, as Reach finds them, without the check of their names.
    private static void Collect(GesSchema schema, HashSet<GesSchema> seen)
    {
        if (!seen.Add(schema)) return;
        foreach (var field in schema.Fields)
            foreach (var type in field.Alternatives) Collect(type, seen);
        foreach (var member in schema.Members) Collect(member, seen);
    }

    private static void Collect(GesSchemaType type, HashSet<GesSchema> seen)
    {
        if (type.Schema is { } schema) Collect(schema, seen);
        foreach (var element in type.Element) Collect(element, seen);
    }

    private static string Describe(GesSchemaSet set, GesModelType type) => Describe(set.Schema(type.Lookup));

    // A field that a schema lends with `with` takes one member name in its interface or protocol and in every type that takes
    // it: like a field named after its own type, it is renamed where it is named like the lending schema or one taking it.
    private static void RenameLent(GesModelLayout layout)
    {
        foreach (var protocol in layout.Protocols)
        {
            var owners = new HashSet<string>(StringComparer.Ordinal) { protocol.Name };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var other in layout.Protocols)
                    if (!owners.Contains(other.Name) && other.Takes.Exists(owners.Contains)) grew |= owners.Add(other.Name);
                foreach (var type in layout.Types)
                    if (!owners.Contains(type.Name) && type.Takes.Exists(owners.Contains)) grew |= owners.Add(type.Name);
            }

            foreach (var field in protocol.Fields)
            {
                if (!owners.Contains(GesSchemaPlanner.Pascal(field.Name))) continue;
                field.Renamed = true;
                foreach (var type in layout.Types)
                    if (owners.Contains(type.Name))
                        foreach (var taken in type.Fields)
                            if (taken.Name == field.Name) taken.Renamed = true;
            }
        }
    }

    private static void Protocols(GesSchema schema, SortedDictionary<string, GesSchema> protocols)
    {
        foreach (var take in schema.Takes)
            if (take.IsUnchanged && !protocols.ContainsKey(take.Schema.Name))
            {
                protocols.Add(take.Schema.Name, take.Schema);
                Protocols(take.Schema, protocols);
            }
    }

    // Whether generated code names the field's type alike in every type: not a union, Flags or a closed Tag written in place.
    private static bool Shared(GesModelValue value)
    {
        switch (value.Kind)
        {
            case GesModelKind.Union:
                var present = value.Alternatives.FindAll(alternative => alternative.Value.Kind != GesModelKind.Nothing);
                return present.Count == 1 ? Shared(present[0].Value) : value.Union.Length > 0;
            case GesModelKind.Flags:
                return false;
            case GesModelKind.Tag:
                return value.Tags.Count == 0 || value.TagSet.Length > 0;
            case GesModelKind.List:
                return value.Element is null || Shared(value.Element.Value);
            case GesModelKind.Failure:
                return Shared(value.Alternatives[0].Value);
            default:
                return true;
        }
    }

    // Schemas, messages and sets have separate namespaces, so each kind has its own key, which sorts as the generated name.
    private static string Key(GesSchema schema, string messageSuffix) => schema.Kind switch
    {
        GesSchemaKind.Message => schema.Name + messageSuffix + "\u0001",
        GesSchemaKind.Messages => schema.Name + "\u0002",
        _ => schema.Name
    };

    private static void Reach(GesSchema schema, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles, string messageSuffix)
    {
        var key = Key(schema, messageSuffix);
        if (reached.ContainsKey(key)) return;
        reached.Add(key, schema);
        foreach (var field in schema.Fields)
            foreach (var type in field.Alternatives) Reach(type, reached, handles, messageSuffix);
        foreach (var member in schema.Members) Reach(member, reached, handles, messageSuffix);
    }

    // Model types share one namespace: a message beside a schema or set of its generated name has no second type name.
    private static void CheckNames(IEnumerable<GesSchema> reached, string messageSuffix)
    {
        var names = new Dictionary<string, GesSchema>(StringComparer.Ordinal);
        foreach (var schema in reached)
        {
            var name = GesSchemaLayoutBuilder.TypeName(schema, messageSuffix);
            if (!names.TryGetValue(name, out var known))
            {
                names.Add(name, schema);
                continue;
            }

            var message = known.Kind == GesSchemaKind.Message ? known : schema;
            throw new GesGeneratorException(
                GesGeneratorException.NameCollision,
                $"The model types of {Describe(known)} and {Describe(schema)} are both named '{name}'; "
                + (message.Kind == GesSchemaKind.Message
                    ? "give the message types a suffix with --message-suffix, or put the roots that reach them into different model groups, generated into different namespaces."
                    : "put the roots that reach them into different model groups, generated into different namespaces."));
        }
    }

    private static string Describe(GesSchema schema) => schema.Kind switch
    {
        GesSchemaKind.Message => "the message " + schema.Name,
        GesSchemaKind.Messages => "the message set " + schema.Name,
        _ => "the schema :" + schema.Name
    };

    private static void Reach(GesSchemaType type, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles, string messageSuffix)
    {
        if (type.Schema is { } schema) Reach(schema, reached, handles, messageSuffix);
        if (type.HandleType is { } handle) Reach(handle, handles);
        foreach (var element in type.Element) Reach(element, reached, handles, messageSuffix);
    }

    // A handle type brings its `<Name>Handle` and the root handle type of a type with a part, whose `<Name>Handle` it holds. It never brings
    // its state schema: the generated handle names the state in documentation only, so the state is a model type only where
    // a root reaches it otherwise, as in the wire layout.
    private static void Reach(GesHandleType handle, SortedDictionary<string, GesHandleType> handles)
    {
        if (handles.ContainsKey(handle.Name)) return;
        handles.Add(handle.Name, handle);
        if (handle.Root is { } root) Reach(root, handles);
    }

    private static GesModelField Field(string name, string path, GesReadOnlyArray<GesSchemaType> alternatives)
    {
        var field = new GesModelField { Name = name, Path = path };
        if (alternatives.Count == 1)
        {
            field.Value = Value(alternatives[0], path);
            field.Value.Named = alternatives[0].Named;
            return field;
        }

        field.Value = new GesModelValue { Kind = GesModelKind.Union, Union = alternatives[0].Union };
        var byUnit = CountsQuantities(alternatives);
        foreach (var alternative in alternatives)
        {
            var type = GesSchemaType.AlternativeTypeName(alternative.Kind, alternative.Kind == GesSchemaTypeKind.Handle ? alternative.HandleType!.Name : alternative.Schema?.Name ?? "", alternative.Unit, byUnit);
            var given = GesSchemaType.AlternativeLabel(alternative.Label, alternative.Kind, alternative.Unit, byUnit);
            var label = given.Length > 0 ? given : type.TrimStart('@');
            var value = Value(alternative, path + ":" + type);
            value.Named = alternative.Named;
            field.Value.Alternatives.Add(new GesModelField { Name = label, Path = path + ":" + type, Value = value });
        }

        return field;
    }

    // Whether a union holds several Quantity alternatives, which its unit then names (specs/Schemas.md#rules).
    internal static bool CountsQuantities(GesReadOnlyArray<GesSchemaType> alternatives)
    {
        var quantities = 0;
        foreach (var alternative in alternatives)
            if (alternative.Kind == GesSchemaTypeKind.Quantity) quantities++;
        return quantities > 1;
    }

    private static GesModelValue Value(GesSchemaType type, string path)
    {
        var value = new GesModelValue();
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean:
                value.Kind = GesModelKind.Boolean;
                break;
            case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity:
                value.Kind = GesModelKind.Number;
                value.Type = GesSchemaLayoutBuilder.TypeName(type.Kind);
                value.Unit = GesSchemaLayoutBuilder.UnitName(type.Kind, type.Unit);
                value.Integer = type.IsInteger;
                value.Wrapping = type.IsWrapping;
                value.Lower = Bound(type.Lower);
                value.Upper = Bound(type.Upper);
                value.Step = Bound(type.Step);
                break;
            case GesSchemaTypeKind.Tag:
                value.Kind = GesModelKind.Tag;
                value.Tags.AddRange(type.Tags);
                value.TagSet = type.TagSet;
                value.Max = type.Max;
                value.Constraint = Constraint(type);
                break;
            case GesSchemaTypeKind.Flags:
                value.Kind = GesModelKind.Flags;
                value.Tags.AddRange(type.Tags);
                break;
            case GesSchemaTypeKind.Text:
                value.Kind = GesModelKind.Text;
                value.Max = type.Max;
                value.Untrimmed = type.IsUntrimmed;
                value.Constraint = Constraint(type);
                break;
            case GesSchemaTypeKind.Type:
                value.Kind = GesModelKind.TypeValue;
                value.Constraint = type.HandleType is { } bound ? " of @" + bound.Name
                    : type.Schema is { } schema ? " of :" + schema.Name
                    : type.BoundType.Length > 0 ? " of :" + type.BoundType
                    : type.Bound == GesSchemaTypeBound.Handle ? " handle"
                    : type.Bound == GesSchemaTypeBound.Schema ? " schema"
                    : type.Bound == GesSchemaTypeBound.Named ? " named" : "";
                break;
            case GesSchemaTypeKind.Handler:
                value.Kind = GesModelKind.Handler;
                value.Constraint = Constraint(type);
                break;
            case GesSchemaTypeKind.HandlerSet:
                value.Kind = GesModelKind.HandlerSet;
                break;
            case GesSchemaTypeKind.Dependent:
                value.Kind = GesModelKind.Dependent;
                value.Constraint = (type.AnchorKind == GesSchemaAnchorKind.TypeAt ? "type at " : "value of ") + type.Anchor;
                break;
            case GesSchemaTypeKind.Bytes:
                value.Kind = GesModelKind.Bytes;
                value.Max = type.Max;
                break;
            case GesSchemaTypeKind.List when type.Element.Count > 0:
                value.Kind = GesModelKind.List;
                value.Max = type.Max;
                value.Fixed = type.IsExact;
                value.Depth = type.Depth;
                value.Element = Field("[]", path + "[]", type.Element);
                value.Constraint = Constraint(type);
                break;
            case GesSchemaTypeKind.List:
                value.Kind = GesModelKind.Values;
                break;
            case GesSchemaTypeKind.Map when type.HandleType is { } key:
                value.Kind = GesModelKind.HandleMap;
                value.Handle = key.Name;
                value.Max = type.Max;
                value.Element = Field("[]", path + "[].value", type.Element);
                break;
            case GesSchemaTypeKind.Map:
                value.Kind = GesModelKind.Map;
                break;
            case GesSchemaTypeKind.Handle:
                value.Kind = GesModelKind.Handle;
                value.Handle = type.HandleType!.Name;
                value.Versioned = type.IsVersioned;
                break;
            case GesSchemaTypeKind.Dice:
                value.Kind = GesModelKind.Dice;
                value.Max = type.Max;
                value.Lower = Bound(type.Lower);
                value.Upper = Bound(type.Upper);
                break;
            case GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc:
                value.Kind = type.Kind switch
                {
                    GesSchemaTypeKind.Point => GesModelKind.Point,
                    GesSchemaTypeKind.Vector => GesModelKind.Vector,
                    GesSchemaTypeKind.Box => GesModelKind.Box,
                    GesSchemaTypeKind.Disc => GesModelKind.Disc,
                    _ => GesModelKind.Poly
                };
                value.Unit = GesSchemaLayoutBuilder.UnitName(type.Kind, type.Unit);
                value.Max = type.Max;
                foreach (var axis in type.Axes) value.Axes.Add(axis.Name);
                break;
            case GesSchemaTypeKind.Reference:
                value.Kind = GesModelKind.Schema;
                value.Schema = type.Schema!.Name;
                value.Packed = type.Schema.PackedWidth > 0;
                value.Open = type.Schema.IsOpen;
                break;
            case GesSchemaTypeKind.Nothing:
                value.Kind = GesModelKind.Nothing;
                break;
            case GesSchemaTypeKind.Failure:
                value.Kind = GesModelKind.Failure;
                var tags = new GesModelValue { Kind = GesModelKind.Tag };
                tags.Tags.AddRange(type.Tags);
                value.Alternatives.Add(new GesModelField { Name = "tag", Path = path + ".tag", Value = tags });
                if (type.Schema is { } details)
                    value.Alternatives.Add(new GesModelField
                    {
                        Name = "details",
                        Path = path + ".details",
                        Optional = true,
                        Value = new GesModelValue { Kind = GesModelKind.Schema, Schema = details.Name, Packed = details.PackedWidth > 0, Open = details.IsOpen }
                    });
                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                value.Kind = GesModelKind.Temporal;
                value.Temporal = temporal;
                value.TemporalLower = type.Lower is { } lower ? GesSchemaTemporal.Count(lower.Significand, lower.Exponent) : null;
                value.TemporalUpper = type.Upper is { } upper ? GesSchemaTemporal.Count(upper.Significand, upper.Exponent) : null;
                value.DurationForm = type.DurationForm;
                break;
            default:
                throw new GesGeneratorException(GesGeneratorException.Unsupported, $"A {type.Kind} at '{path}' has no model type.");
        }

        return value;
    }

    // The anchor of a Text, Tag, Handler or List as a reader writes it after the type.
    private static string Constraint(GesSchemaType type) => type.AnchorKind switch
    {
        GesSchemaAnchorKind.Path => " path in " + type.Anchor + (type.Roots.Count > 0 ? " with roots " + string.Join(", ", type.Roots) : "")
            + (type.IsRelative ? " relative" : "") + (type.RelativeTo.Length > 0 ? " to " + type.RelativeTo : "")
            + (type.RelativeToEnclosing.Length > 0 ? " to enclosing " + type.RelativeToEnclosing : "") + type.EnclosingTagClause,
        GesSchemaAnchorKind.Name => " name in " + type.Anchor + type.ConditionClause,
        GesSchemaAnchorKind.Argument => " argument of " + type.Anchor,
        GesSchemaAnchorKind.Handler => " in " + type.Anchor,
        GesSchemaAnchorKind.Covering => " covering " + type.Anchor + type.ConditionClause,
        _ => ""
    };

    private static string? Bound(GesSchemaBound? bound)
    {
        if (bound is not { } value) return null;
        return value.IsParameter ? value.Parameter : value.Significand.ToString(CultureInfo.InvariantCulture) + "e" + value.Exponent.ToString(CultureInfo.InvariantCulture);
    }
}

// The canonical JSON form of a model layout, in the manner of the generation layout.
internal static class GesModelLayoutJson
{
    internal static string Write(GesModelLayout layout)
    {
        var json = new GesSchemaLayoutJson.Writer();
        json.BeginObject();
        json.Number("model", GesModelLayout.Version);
        json.Strings("roots", layout.Roots);
        json.BeginArray("types");
        // Only a generation with a model set tells its kinds of types apart, so that other layouts stay unchanged.
        var kinds = layout.Types.Exists(type => type.Kind == GesSchemaKind.Messages);
        foreach (var type in layout.Types) Type(json, type, kinds);
        json.EndArray();
        if (layout.Protocols.Count > 0)
        {
            json.BeginArray("protocols");
            foreach (var protocol in layout.Protocols) Protocol(json, protocol);
            json.EndArray();
        }

        // Only a model that reaches handle types names them, so that other layouts stay unchanged.
        if (layout.Handles.Count > 0)
        {
            json.BeginArray("handles");
            foreach (var handle in layout.Handles) Handle(json, handle);
            json.EndArray();
        }

        // Likewise only a model that names a named type of one alternative lists it.
        if (layout.NamedTypes.Count > 0)
        {
            json.BeginArray("namedTypes");
            foreach (var named in layout.NamedTypes.Values)
            {
                json.BeginObject();
                json.String("name", named.Name);
                json.Key("type");
                Value(json, named.Value);
                json.EndObject();
            }

            json.EndArray();
        }

        json.EndObject();
        return json.ToString();
    }

    // A type as the layout lists it; `kinds` tells schemas, messages and sets apart.
    private static void Type(GesSchemaLayoutJson.Writer json, GesModelType type, bool kinds)
    {
        json.BeginObject();
        json.String("name", type.Declared);
        if (kinds) json.String("kind", type.Kind switch { GesSchemaKind.Message => "message", GesSchemaKind.Messages => "messages", _ => "schema" });
        json.String("hash", GesSchemaLayoutJson.Hex(type.Hash));
        if (type.Packed?.Type(type.Name) is { } packed)
        {
            json.Number("packedWidth", packed.PackedWidth);
            json.Number("packedBits", packed.PackedBits);
        }

        // Only an open schema says so, so that other layouts stay unchanged.
        if (type.Open) json.Boolean("open", true);
        if (type.Kind != GesSchemaKind.Messages || type.Fields.Count > 0)
        {
            json.BeginArray("fields");
            foreach (var field in type.Fields) Field(json, field, member: true);
            json.EndArray();
        }

        if (type.Kind == GesSchemaKind.Message) json.Strings("tags", type.Tags);
        if (type.Kind == GesSchemaKind.Messages) json.Strings("members", type.Members);
        GesSchemaLayoutJson.Constants(json, type.Constants);
        GesSchemaLayoutJson.Computed(json, type.Computed);
        GesSchemaLayoutJson.Matches(json, type.Matches);
        if (type.Takes.Count > 0) json.Strings("takes", type.Takes);
        if (type.Conversions.Count > 0)
        {
            json.BeginArray("conversions");
            foreach (var conversion in type.Conversions)
            {
                json.BeginObject();
                json.String("source", conversion.Source);
                json.Strings("paths", conversion.Paths.ConvertAll(path => string.Join(".", path)));
                json.EndObject();
            }

            json.EndArray();
        }

        json.EndObject();
    }

    private static void Protocol(GesSchemaLayoutJson.Writer json, GesModelProtocol protocol)
    {
        json.BeginObject();
        json.String("name", protocol.Name);
        json.Boolean("abstract", protocol.Abstract);
        json.Strings("takes", protocol.Takes);
        json.BeginArray("fields");
        foreach (var field in protocol.Fields) Field(json, field, member: true);
        json.EndArray();
        json.EndObject();
    }

    private static void Handle(GesSchemaLayoutJson.Writer json, GesModelHandle handle)
    {
        json.BeginObject();
        json.String("name", handle.Name);
        json.String("hash", GesSchemaLayoutJson.Hex(handle.Hash));
        if (handle.State.Length > 0) json.String("state", handle.State);
        json.String("version", GesLayoutHandle.VersionName(handle.Version));
        if ((handle.Root ?? handle.PartlessRoot) is not null) json.String("form", handle.Keyed ? "keyed" : "attached");
        if (handle.Root is { } root)
        {
            json.String("root", root);
            json.Key("part");
            Key(json, handle.Part, handle.Named);
        }
        else
        {
            if (handle.PartlessRoot is { } partless) json.String("root", partless);
            json.Key("id");
            Key(json, handle.Id, handle.Named);
        }

        if (handle.Projections.Count > 0) json.Strings("projections", handle.Projections);
        json.EndObject();
    }

    // What decides how a schema's model type is generated: its layout entry and the fields renamed after a lending schema.
    internal static string Signature(GesModelType type)
    {
        var json = new GesSchemaLayoutJson.Writer();
        Type(json, type, kinds: true);
        return json + string.Concat(type.Fields.ConvertAll(field => field.Renamed ? "1" : "0"));
    }

    internal static string Signature(GesModelProtocol protocol)
    {
        var json = new GesSchemaLayoutJson.Writer();
        Protocol(json, protocol);
        return json + string.Concat(protocol.Fields.ConvertAll(field => field.Renamed ? "1" : "0"));
    }

    internal static string Signature(GesModelField union)
    {
        var json = new GesSchemaLayoutJson.Writer();
        Field(json, union, member: false);
        return json.ToString();
    }

    internal static string Signature(GesModelHandle handle)
    {
        var json = new GesSchemaLayoutJson.Writer();
        Handle(json, handle);
        return json.ToString();
    }

    // An id or part, with `named` after `kind` like a field's type when it is written as a named type.
    private static void Key(GesSchemaLayoutJson.Writer json, GesHandleKey key, string named)
    {
        json.BeginValueObject();
        if (key.IsText)
        {
            json.String("kind", "text");
            if (named.Length > 0) json.String("named", named);
            json.Number("max", key.MaxLength);
        }
        else
        {
            json.String("kind", "integer");
            if (named.Length > 0) json.String("named", named);
            json.Number("lower", key.Minimum);
            json.Number("upper", key.Maximum);
        }

        json.EndObject();
    }

    private static void Field(GesSchemaLayoutJson.Writer json, GesModelField field, bool member, bool value = false)
    {
        if (value) json.BeginValueObject();
        else json.BeginObject();
        json.String("name", field.Name);
        json.String("path", field.Path);
        if (member)
        {
            json.Boolean("optional", field.Optional);
            json.Boolean("key", field.Key);
            if (field.Unlabeled) json.Boolean("unlabeled", true);
            field.Default?.Write(json);
        }

        json.Key("type");
        Value(json, field.Value);
        json.EndObject();
    }

    private static void Value(GesSchemaLayoutJson.Writer json, GesModelValue value)
    {
        json.BeginValueObject();
        json.String("kind", value.Kind == GesModelKind.Temporal ? GesSchemaLayoutJson.TemporalName(value.Temporal) : Kind(value.Kind));
        if (value.Named.Length > 0) json.String("named", value.Named);
        switch (value.Kind)
        {
            case GesModelKind.Temporal:
                if (value.Temporal == GesSchemaTypeKind.Duration) json.String("form", GesSchemaLayoutJson.DurationFormName(value.DurationForm));
                Optional(json, "lower", value.TemporalLower);
                Optional(json, "upper", value.TemporalUpper);
                break;
            case GesModelKind.Number:
                json.String("type", value.Type);
                json.String("unit", value.Unit);
                json.Boolean("integer", value.Integer);
                json.Boolean("wrapping", value.Wrapping);
                Optional(json, "lower", value.Lower);
                Optional(json, "upper", value.Upper);
                Optional(json, "step", value.Step);
                break;
            case GesModelKind.Tag:
                json.Strings("tags", value.Tags);
                if (value.TagSet.Length > 0) json.String("tagSet", value.TagSet);
                Optional(json, "max", value.Max);
                break;
            case GesModelKind.Flags:
                json.Strings("tags", value.Tags);
                break;
            case GesModelKind.Text or GesModelKind.Bytes:
                Optional(json, "max", value.Max);
                if (value.Untrimmed) json.Boolean("untrimmed", true);
                break;
            case GesModelKind.List:
                Optional(json, "max", value.Max);
                if (value.Fixed) json.Boolean("fixed", true);
                if (value.Depth > 0) json.Number("depth", value.Depth);
                json.Key("element");
                Field(json, value.Element!, member: false, value: true);
                break;
            case GesModelKind.Dice:
                Optional(json, "max", value.Max);
                Optional(json, "lower", value.Lower);
                Optional(json, "upper", value.Upper);
                break;
            case GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Disc:
                json.String("unit", value.Unit);
                json.Strings("axes", value.Axes);
                break;
            case GesModelKind.Poly:
                json.String("unit", value.Unit);
                json.Strings("axes", value.Axes);
                Optional(json, "max", value.Max);
                break;
            case GesModelKind.Schema:
                json.String("name", value.Schema);
                break;
            case GesModelKind.Failure:
                json.BeginArray("fields");
                foreach (var part in value.Alternatives) Field(json, part, member: true);
                json.EndArray();
                break;
            case GesModelKind.Union:
                if (value.Union.Length > 0) json.String("union", value.Union);
                json.BeginArray("alternatives");
                foreach (var alternative in value.Alternatives) Field(json, alternative, member: false);
                json.EndArray();
                break;
            case GesModelKind.Handle:
                json.String("name", value.Handle);
                json.Boolean("versioned", value.Versioned);
                break;
            case GesModelKind.HandleMap:
                json.String("key", value.Handle);
                Optional(json, "max", value.Max);
                json.Key("value");
                Field(json, value.Element!, member: false, value: true);
                break;
        }

        json.EndObject();
    }

    private static void Optional(GesSchemaLayoutJson.Writer json, string key, string? value)
    {
        if (value is null) json.Null(key);
        else json.String(key, value);
    }

    private static void Optional(GesSchemaLayoutJson.Writer json, string key, long? value)
    {
        if (value is { } number) json.Number(key, number);
        else json.Null(key);
    }

    internal static string Kind(GesModelKind kind) => kind switch
    {
        GesModelKind.Boolean => "boolean",
        GesModelKind.Number => "number",
        GesModelKind.Tag => "tag",
        GesModelKind.Flags => "flags",
        GesModelKind.Text => "text",
        GesModelKind.Bytes => "bytes",
        GesModelKind.List => "list",
        GesModelKind.Dice => "dice",
        GesModelKind.Point => "point",
        GesModelKind.Vector => "vector",
        GesModelKind.Box => "box",
        GesModelKind.Poly => "poly",
        GesModelKind.Disc => "disc",
        GesModelKind.Schema => "schema",
        GesModelKind.Union => "union",
        GesModelKind.Map => "map",
        GesModelKind.Values => "values",
        GesModelKind.Handle => "handle",
        GesModelKind.HandleMap => "handleMap",
        GesModelKind.TypeValue => "type",
        GesModelKind.Handler => "handler",
        GesModelKind.HandlerSet => "handlerSet",
        GesModelKind.Dependent => "dependent",
        GesModelKind.Failure => "failure",
        _ => "nothing"
    };
}
