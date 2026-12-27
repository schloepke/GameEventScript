// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// The language-neutral generation layout: every type reached from the roots, bound once with the given parameters. Emitters
// read only this model, and its JSON form is compared between the ports.
internal sealed class GesSchemaLayout
{
    internal const int Version = 1;

    internal GesSchemaLayout(List<string> roots, List<string> rootNames, List<GesLayoutParameter> parameters, List<GesLayoutType> types, List<GesLayoutHandle> handles, List<GesLayoutNetwork> networks, List<GesSchemaSource> sources)
    {
        Handles = handles;
        Roots = roots;
        RootNames = rootNames;
        Parameters = parameters;
        Types = types;
        Networks = networks;
        Sources = sources;
    }

    // The roots in order as generated type names: the given ones, each network followed by the roots of its routes that are
    // no root yet.
    internal List<string> Roots { get; }

    // The roots as a schema set looks them up, in the order of Roots: the declared name, written `:Name` or `Name()` where
    // the set declares it in both namespaces. Generated code binds them, and the JSON, headers and manifests name them.
    internal List<string> RootNames { get; }

    internal List<GesLayoutParameter> Parameters { get; }

    internal List<GesLayoutType> Types { get; }

    // The handle types the roots reach, the roots of types with a root and network owners included, ordered by name.
    internal List<GesLayoutHandle> Handles { get; }

    internal GesLayoutHandle Handle(string name) => Handles.Find(handle => handle.Name == name) ?? throw new InvalidOperationException($"Handle '@{name}' is not in the layout.");

    // The networks among the roots, in root order.
    internal List<GesLayoutNetwork> Networks { get; }

    // The sources the schemas come from, under their file names, which code that converts GES values embeds. Not part of the JSON.
    internal List<GesSchemaSource> Sources { get; }

    // Whether the sources are GES's own schemas, whose embedded copies generated code parses as such.
    internal bool Builtin { get; set; }

    internal GesLayoutType Type(string name) => Types.Find(type => type.Name == name) ?? throw new InvalidOperationException($"Type '{name}' is not in the layout.");

    // The name a schema set looks a root up by.
    internal string RootName(string root) => RootNames[Roots.IndexOf(root)];

    internal GesLayoutNetwork? Network(string name) => Networks.Find(network => network.Name == name);

    // The hashes a root reports in headers and manifests: a network has its network hash and no binding hash.
    internal (ulong Hash, ulong? BindingHash) RootHashes(string root)
    {
        if (Network(root) is { } network) return (network.Hash, null);
        var type = Type(root);
        return (type.Hash, type.BindingHash);
    }
}

// A network root: its hash bound with the layout's parameters and its routes in declared order.
internal sealed class GesLayoutNetwork(string name, ulong hash, List<GesLayoutRoute> routes, List<GesLayoutOwner> owners, List<GesLayoutOwner> attached,
    List<GesLayoutSubscription> subscriptions, GesResolvedParty[] parties, bool trimsText, List<GesLayoutStore> stores)
{
    // The stores in store order, only when the owners alone do not tell them (specs/Schemas.md#generation-layout); else empty.
    internal List<GesLayoutStore> Stores { get; } = stores;

    // The party values in declared order.
    internal GesResolvedParty[] Parties { get; } = parties;

    // Whether the network says `trim text from client`.
    internal bool TrimsText { get; } = trimsText;

    // The views of the `owns` routes by handle type and view, one per route without a block.
    internal List<GesLayoutOwner> Owners { get; } = owners;

    // The `attached` lines of the blocks by handle type; each shows the full state of its type.
    internal List<GesLayoutOwner> Attached { get; } = attached;

    // The views and then the attached lines: what generated code names a rule function or a cache for.
    internal List<GesLayoutOwner> Lines { get; } = [.. owners, .. attached];

    // The `subscribes` routes by handle type and view.
    internal List<GesLayoutSubscription> Subscriptions { get; } = subscriptions;

    internal string Name { get; } = name;

    internal ulong Hash { get; } = hash;

    internal List<GesLayoutRoute> Routes { get; } = routes;
}

// One view of an `owns` route: the side, `client` or `server`, the handle type's name without `@`, the projection the other side
// reads, empty without one, whether the owner sends state along, whether it accepts changes from the other side, and its
// visibility rule, null without one. `view` is the projection when the network lists several views of the type, whose
// generated members then name it, and empty otherwise.
internal sealed class GesLayoutOwner(string side, string handle, string projection, string view, bool sendingState, bool acceptingChanges, GesResolvedComputed? visibility)
{
    internal string View { get; } = view;

    internal GesResolvedComputed? Visibility { get; } = visibility;

    internal string Side { get; } = side;

    internal string Handle { get; } = handle;

    internal string Projection { get; } = projection;

    internal bool SendingState { get; } = sendingState;

    internal bool AcceptingChanges { get; } = acceptingChanges;
}

// One store: the handle type's name without `@`, the owning side, `client` or `server`, the schema the other side reads, whether
// the owner sends state along and accepts changes, whether the other side subscribes to it, and whether its entries carry no
// version although the type has one. With several views of the type, `readBy` names the further projections whose handles read
// this view (specs/Network.md#reading-handles), by name.
internal sealed class GesLayoutStore(string handle, string side, string view, List<string> readBy, bool sendingState, bool acceptingChanges, bool subscribed, bool withoutVersion)
{
    internal List<string> ReadBy { get; } = readBy;

    internal string Handle { get; } = handle;

    internal string Side { get; } = side;

    internal string View { get; } = view;

    internal bool SendingState { get; } = sendingState;

    internal bool AcceptingChanges { get; } = acceptingChanges;

    internal bool Subscribed { get; } = subscribed;

    internal bool WithoutVersion { get; } = withoutVersion;
}

// One `subscribes` route: the subscribing side, `client` or `server`, the handle type's name without `@`, and the projection of
// the view when the network lists several views of the type, else empty.
internal sealed class GesLayoutSubscription(string side, string handle, string view)
{
    internal string View { get; } = view;

    internal string Side { get; } = side;

    internal string Handle { get; } = handle;
}

// A handle type: its name without `@`, its handle hash, its state schema's type name (empty without state) and the encodings of
// its identity, an `integer` or `text` id and its version, or for a type with a part the root's name, the part and, keyed, its own
// version. A revision has its integer encoding.
internal sealed class GesLayoutHandle
{
    internal string Name = "";
    internal ulong Hash;
    internal string State = "";
    internal GesLayoutEncoding? Id;
    internal GesHandleVersionKind Version;
    internal GesLayoutEncoding? Revision;
    internal string Root = "";
    internal GesLayoutEncoding? Part;

    // The root of a type without a part, which encodes like a type without a root with its root's id.
    internal string PartlessRoot = "";

    // Whether the type is keyed by its root rather than attached to it.
    internal bool Keyed;

    // The form that the handle type `<Name>Handle` checks, shared with models.
    internal GesModelHandle Model = new();

    internal bool HasPart => Root.Length > 0;

    internal bool Versioned => Version != GesHandleVersionKind.None;

    internal static string VersionName(GesHandleVersionKind kind) => kind switch
    {
        GesHandleVersionKind.Revision => "revision",
        GesHandleVersionKind.Sha1 => "sha1",
        GesHandleVersionKind.Sha256 => "sha256",
        GesHandleVersionKind.GesHash => "ges",
        _ => "none"
    };
}

// One route: its side `client` or `server`, its verb `sends` or `publishes`, its root, its class `reliable`, `latest` or
// `bulk` and its rate in microseconds, 0 without one.
internal sealed class GesLayoutRoute(int index, string side, string verb, string root, string type, string rootName, bool schema, string deliveryClass, long rateMicroseconds)
{
    internal int Index { get; } = index;

    internal string Side { get; } = side;

    internal string Verb { get; } = verb;

    // The declared name of the root, which names the route's constants.
    internal string Root { get; } = root;

    // The generated type of the root, the root's name with the message suffix for a message.
    internal string Type { get; } = type;

    // The root as a schema set looks it up, see GesSchemaLayout.RootNames.
    internal string RootName { get; } = rootName;

    // Whether the root is a schema, which the source names with `:`; a message or message set goes by its bare name.
    internal bool IsSchema { get; } = schema;

    // The root as the route spells it in source: a schema with `:`, a message or message set by its name.
    internal string Written => IsSchema ? ":" + Root : Root;

    internal string Class { get; } = deliveryClass;

    internal long RateMicroseconds { get; } = rateMicroseconds;

    // The route as its network declares it, with its rate in seconds or milliseconds, for generated documentation.
    internal string Spelling => $"{Side} {Verb} {Written} {Class}" + (RateMicroseconds > 0 ? " at most every " + Rate(RateMicroseconds) : "");

    // A rate in the largest of `s` and `ms` that writes it exactly, as many digits as it needs.
    internal static string Rate(long microseconds)
    {
        if (microseconds % 1_000_000 == 0) return (microseconds / 1_000_000).ToString(CultureInfo.InvariantCulture) + "s";
        var whole = (microseconds / 1000).ToString(CultureInfo.InvariantCulture);
        var fraction = microseconds % 1000;
        return fraction == 0 ? whole + "ms" : whole + "." + fraction.ToString("000", CultureInfo.InvariantCulture).TrimEnd('0') + "ms";
    }

    // The name of the route's constants: side, verb and root, which identify a route within its network.
    internal string Name => (Side == "client" ? "Client" : "Server") + (Verb == "sends" ? "Sends" : "Publishes") + Root;
}

internal sealed class GesLayoutParameter(string name, string type, string unit, string value, string literal)
{
    internal string Name { get; } = name;

    internal string Type { get; } = type;

    internal string Unit { get; } = unit;

    // The exact decimal in base units, as the binding hash spells it.
    internal string Value { get; } = value;

    // The value as a literal that binds to the same hash, which generated code passes when it binds its schemas.
    internal string Literal { get; } = literal;
}

// The default of a field: its kind, `number`, `boolean`, `tag`, `text`, `field`, `record` or `empty`, and its value, a canonical
// decimal in base units, a Boolean, a tag without `#`, a text or a sibling field's name; a record lists the fields it names with
// their defaults.
internal sealed class GesLayoutDefault
{
    internal GesSchemaDefaultKind Kind;
    internal string Value = "";
    internal bool Boolean;
    internal List<GesLayoutDefaultEntry> Entries = [];

    internal static GesLayoutDefault? Of(GesSchemaFieldInfo field) => field.Default is { } fallback ? Of(fallback) : null;

    private static GesLayoutDefault Of(GesSchemaDefaultInfo fallback)
    {
        var result = new GesLayoutDefault
        {
            Kind = fallback.Kind,
            Boolean = fallback.Boolean,
            Value = fallback.Number is { } number
                ? number.Significand.ToString(System.Globalization.CultureInfo.InvariantCulture) + "e" + number.Exponent.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : fallback.Name
        };
        foreach (var entry in fallback.Entries) result.Entries.Add(new GesLayoutDefaultEntry { Name = entry.Name, Value = Of(entry.Value) });
        return result;
    }

    internal void Write(GesSchemaLayoutJson.Writer json)
    {
        json.Key("default");
        json.BeginValueObject();
        json.String("kind", Kind switch
        {
            GesSchemaDefaultKind.Number => "number",
            GesSchemaDefaultKind.Boolean => "boolean",
            GesSchemaDefaultKind.Tag => "tag",
            GesSchemaDefaultKind.Text => "text",
            GesSchemaDefaultKind.Record => "record",
            GesSchemaDefaultKind.Empty => "empty",
            _ => "field"
        });
        if (Kind == GesSchemaDefaultKind.Record)
        {
            json.BeginArray("entries");
            foreach (var entry in Entries)
            {
                json.BeginObject();
                json.String("name", entry.Name);
                entry.Value.Write(json);
                json.EndObject();
            }

            json.EndArray();
        }
        else if (Kind == GesSchemaDefaultKind.Boolean) json.Boolean("value", Boolean);
        else if (Kind != GesSchemaDefaultKind.Empty) json.String("value", Value);
        json.EndObject();
    }
}

// A field a record default names, with its value.
internal sealed class GesLayoutDefaultEntry
{
    internal string Name = "";
    internal GesLayoutDefault Value = null!;
}

// A `let` of a schema: its kind, unit, exact value in base units and whether it is a whole Number within Int64.
internal sealed class GesLayoutConstant
{
    internal string Name = "";
    internal string Type = "";
    internal string Unit = "";
    internal long Significand;
    internal int Exponent;
    internal bool Integer;

    // The unit symbol or `%` that a literal of it ends with, for generated documentation; not part of the JSON.
    internal string Suffix = "";

    internal string Value => Significand.ToString(System.Globalization.CultureInfo.InvariantCulture) + "e" + Exponent.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static List<GesLayoutConstant> Of(GesSchema schema)
    {
        var constants = new List<GesLayoutConstant>();
        foreach (var constant in schema.Constants)
            constants.Add(new GesLayoutConstant
            {
                Name = constant.Name,
                Type = GesSchemaLayoutBuilder.TypeName(constant.Kind),
                Unit = GesSchemaLayoutBuilder.UnitName(constant.Kind, constant.Unit),
                Significand = constant.Value.Significand,
                Exponent = constant.Value.Exponent,
                Integer = constant.IsInteger,
                Suffix = constant.Kind == GesSchemaTypeKind.Percentage ? "%" : constant.Kind == GesSchemaTypeKind.Quantity ? constant.Unit.ToSuffix() : ""
            });
        return constants;
    }
}

internal sealed class GesLayoutType
{
    // The generated type name: the declared name, with the message suffix for a message.
    internal string Name = "";

    // The declared name, which values, documents, diagnostics and the JSON use.
    internal string Declared = "";

    // The name a schema set looks the type up by: the declared name, `:Name` or `Name()` when a schema or set and a
    // message share it.
    internal string Lookup = "";

    // The name of the source that declares it, which places it in split output.
    internal string Source = "";
    internal GesSchemaKind Kind;
    internal ulong Hash;
    internal ulong BindingHash;
    internal List<string> BindingHashDepends = [];
    internal long MaxByteCount;
    internal List<string> MaxByteCountDepends = [];
    internal List<GesLayoutField> Fields = [];
    internal List<GesLayoutConstant> Constants = [];

    // The fields written `computed by`, which are never encoded, with their checked expressions.
    internal GesResolvedComputed[] Computed = [];
    internal List<string> Tags = [];
    // A message set's members as generated type names and as declared names, which name its cases.
    internal List<string> Members = [];
    internal List<string> MemberNames = [];
    internal int MemberWidth;

    // A packed schema's word: its width of 8, 16, 32 or 64 bits and the bits its fields take; 0 for other types.
    internal int PackedWidth;
    internal int PackedBits;

    // Whether `extend schema` blocks may add fields, which have no encoding, so an encoder refuses a value that holds one.
    internal bool Open;
}

internal sealed class GesLayoutField
{
    internal string Name = "";
    internal string Path = "";
    internal bool Optional;
    internal bool Key;
    internal bool Unlabeled;
    internal GesLayoutDefault? Default;
    internal GesLayoutEncoding Encoding = new();
}

internal enum GesLayoutKind
{
    Boolean,
    Integer,
    Quantized,
    Float,
    Tag,
    Text,
    Bytes,
    List,
    Point,
    Vector,
    Box,
    Schema,
    Union,
    Nothing,
    Flags,
    Disc,
    Handle,
    HandleMap,

    // A date and time value (specs/Schemas.md#date-and-time): a scalar count with its range, or the parts of a Duration in Corners.
    Temporal,

    // A failure (specs/Schemas.md#failures): the tags of its closed set, or with details its tag and the optional details in Corners.
    Failure
}

internal sealed class GesLayoutEncoding
{
    internal GesLayoutKind Kind;

    // Numbers: what a value is, Number, Quantity or Percentage, and its unit.
    internal string Type = "";
    internal string Unit = "";
    internal bool Range;
    internal bool Wrapping;
    internal long Lower;
    internal ulong MaxIndex;
    internal int Width;

    // The bits a field of fixed width takes on the wire: a Boolean has no layout width but takes one bit.
    internal int Bits => Kind == GesLayoutKind.Boolean ? 1 : Width;
    internal long Numerator;
    internal long TenPower;
    internal double LowerValue;
    internal double UpperValue;
    internal ulong DeltaRange;
    internal int DeltaWidth;
    internal List<string> Depends = [];

    // The named type of one alternative that the value was written as, or empty (specs/Schemas.md#generation-layout).
    internal string Named = "";

    // Tag sets, Texts and lists. A Tag of a named tag set carries its name.
    internal List<string> Tags = [];
    internal string TagSet = "";
    internal bool TagName;

    // A Text written `untrimmed` (specs/Schemas.md#untrimmed-text).
    internal bool Untrimmed;

    // The id of several values a handle's Text holds (specs/Schemas.md#ids-of-several-values): the List of a set, or the
    // name and fields of a record.
    internal GesLayoutEncoding? IdSet;
    internal string IdRecord = "";
    internal List<GesLayoutField> IdFields = [];
    internal long MaxCount;

    // A List of exactly MaxCount elements, whose count the wire leaves out.
    internal bool Fixed;
    internal bool Dice;
    internal bool Poly;
    internal bool Keyed;
    internal int PositionWidth;

    // A keyed List whose elements have a Text key or a Tag key without a set, which compares by its UTF-8 bytes.
    internal bool TextKey;
    internal GesLayoutField? Element;

    // A recursive List: how many records of its schema nest at most, and 0 for every other List.
    internal int Depth;

    // Point and Vector axes, the corners lower and upper of a Box or the centre and the radius of a Disc, union alternatives
    // and schema references. A Disc whose block leaves out the radius has the centre alone. A failure with details has
    // its tag and them.
    internal List<GesLayoutField> Axes = [];
    internal List<GesLayoutField> Corners = [];
    internal List<GesLayoutField> Alternatives = [];
    internal string Schema = "";

    // A handle or a handle Map's key: the handle type's name without `@`, and whether a handle carries its version.
    internal string Handle = "";
    internal bool Versioned;

    // The projection a handle reads through, empty for the full state; the JSON names it where a network lists its stores.
    internal string Projection = "";

    // A date and time value: its type, the lower and upper count of a scalar type, and the form of a Duration.
    internal GesSchemaTypeKind TemporalKind;
    internal long Upper;
    internal GesSchemaDurationForm DurationForm;
}

// Builds the layout from bound schemas. Each reached schema is bound on its own, and a nested schema appears in its parent
// as a reference, since parameters belong to files and a schema binds the same wherever it is reached.
internal static class GesSchemaLayoutBuilder
{
    // Messages have their own namespace, so a message is keyed `Name()`; `(` sorts below every name character, which keeps
    // the order of names that differ.
    internal static GesSchemaLayout Build(GesSchemaSet set, IReadOnlyList<string> roots, GesSchemaParameters parameters, string messageSuffix = "")
    {
        if (roots.Count == 0) throw new GesGeneratorException(GesGeneratorException.Usage, "Specify at least one root.");
        var reached = new SortedDictionary<string, GesSchema>(GesText.ScalarComparer);
        var rootKeys = new List<string>();
        var rootTypes = new List<string>();
        var rootNames = new List<string>();
        var parameterInfos = new SortedDictionary<string, GesSchemaParameterInfo>(GesText.ScalarComparer);
        var networks = new List<GesNetwork>();
        var handles = new SortedDictionary<string, GesHandleType>(GesText.ScalarComparer);
        foreach (var root in roots)
        {
            if (FindNetwork(set, root) is { } network)
            {
                if (rootKeys.Contains(":" + network.Name)) continue;
                rootKeys.Add(":" + network.Name);
                rootTypes.Add(network.Name);
                rootNames.Add(set.NamesBoth(network.Name) ? ":" + network.Name : network.Name);
                // A network makes the roots of its routes roots of the generation.
                networks.Add(network);
                foreach (var route in network.Routes)
                {
                    AddRoot(set, route.Root, rootKeys, rootTypes, rootNames, messageSuffix);
                    Root(route.Root, reached, handles, parameterInfos);
                }

                foreach (var owner in network.Owners) Reach(owner.Handle, reached, handles);
                foreach (var subscription in network.Subscriptions) Reach(subscription.Handle, reached, handles);
                foreach (var line in network.Attached) Reach(line.Handle, reached, handles);

                // A handle party value is held as its handle type's identity.
                foreach (var party in network.Parties)
                    if (party.Type.Handle is { } handle) Reach(set.HandleType(handle.Name), reached, handles);

                continue;
            }

            var schema = set.Schema(root);
            AddRoot(set, schema, rootKeys, rootTypes, rootNames, messageSuffix);
            Root(schema, reached, handles, parameterInfos);
        }

        var layoutParameters = new List<GesLayoutParameter>();
        foreach (var parameter in parameterInfos.Values)
        {
            var value = parameters.TryGet(parameter.Name, out var bound) ? bound.Number.Canonical : "";
            layoutParameters.Add(new GesLayoutParameter(parameter.Name, TypeName(parameter.Kind), UnitName(parameter.Kind, parameter.Unit), value, Literal(parameter.Kind, parameter.Unit, value)));
        }

        var types = new List<GesLayoutType>();
        foreach (var schema in reached.Values) types.Add(Type(set, schema, parameters, messageSuffix, rootKeys.Contains(Key(schema))));
        var layoutHandles = new List<GesLayoutHandle>();
        foreach (var handle in handles.Values) layoutHandles.Add(Handle(handle));
        var layoutNetworks = networks.ConvertAll(network => Network(set, network, parameters, messageSuffix));
        var sources = new List<GesSchemaSource>();
        foreach (var source in set.Sources) sources.Add(new GesSchemaSource(source.Name.Substring(source.Name.LastIndexOfAny(['/', '\\']) + 1), source.Text));
        return new GesSchemaLayout(rootTypes, rootNames, layoutParameters, types, layoutHandles, layoutNetworks, sources) { Builtin = set.Builtin };
    }

    // A network named plainly or `:Name`; a plain name that a message shares is ambiguous.
    private static GesNetwork? FindNetwork(GesSchemaSet set, string name)
    {
        var qualified = name.StartsWith(":", StringComparison.Ordinal);
        var plain = qualified ? name.Substring(1) : name;
        foreach (var network in set.Networks)
        {
            if (network.Name != plain) continue;
            if (!qualified && set.NamesBoth(plain)) set.Schema(plain);
            return network;
        }

        return null;
    }

    private static void AddRoot(GesSchemaSet set, GesSchema schema, List<string> keys, List<string> types, List<string> names, string messageSuffix)
    {
        var key = Key(schema);
        if (keys.Contains(key)) return;
        keys.Add(key);
        types.Add(TypeName(schema, messageSuffix));
        names.Add(set.RootName(schema));
    }

    private static string Key(GesSchema schema) => schema.Kind == GesSchemaKind.Message ? schema.Name + "()" : schema.Name;

    // The generated type name: a message's name ends with the suffix.
    internal static string TypeName(GesSchema schema, string messageSuffix) => schema.Kind == GesSchemaKind.Message ? schema.Name + messageSuffix : schema.Name;

    private static void Root(GesSchema schema, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles, SortedDictionary<string, GesSchemaParameterInfo> parameterInfos)
    {
        Reach(schema, reached, handles);
        foreach (var parameter in schema.Parameters) parameterInfos[parameter.Name] = parameter;
    }

    private static GesLayoutNetwork Network(GesSchemaSet set, GesNetwork network, GesSchemaParameters parameters, string messageSuffix)
    {
        var routes = new List<GesLayoutRoute>();
        foreach (var route in network.Routes)
            routes.Add(new GesLayoutRoute(route.Index, Side(route.Side), route.Verb == GesNetworkVerb.Sends ? "sends" : "publishes",
                route.Root.Name, TypeName(route.Root, messageSuffix), set.RootName(route.Root), route.Root.Kind == GesSchemaKind.Schema, GesBoundNetwork.ClassName(route.DeliveryClass), route.RateMicroseconds));
        var owners = new List<GesLayoutOwner>();
        foreach (var owner in network.Owners)
        {
            var projection = owner.Projection?.Name ?? "";
            owners.Add(new GesLayoutOwner(Side(owner.Side), owner.Handle.Name, projection, Named(owner.Handle, projection), owner.SendsState, owner.AcceptsChanges, owner.Visibility));
        }

        var attached = new List<GesLayoutOwner>();
        foreach (var line in network.Attached) attached.Add(new GesLayoutOwner(Side(line.Side), line.Handle.Name, "", "", line.SendsState, line.AcceptsChanges, line.Visibility));
        var subscriptions = new List<GesLayoutSubscription>();
        foreach (var subscription in network.Subscriptions)
            subscriptions.Add(new GesLayoutSubscription(Side(subscription.Side), subscription.Handle.Name, Named(subscription.Handle, subscription.Projection?.Name ?? "")));
        var bound = network.Bind(parameters);
        var stores = new List<GesLayoutStore>();
        if (network.HasBlockStores)
            foreach (var store in bound.Stores)
                stores.Add(new GesLayoutStore(store.Type.Name, Side(store.Side), store.View.Name, ReadBy(store), store.SendsState, store.AcceptsChanges, store.Subscribed, store.HidesVersion));
        return new GesLayoutNetwork(network.Name, bound.Hash, routes, owners, attached, subscriptions, network.Parties, network.TrimsText, stores);

        static string Side(GesNetworkSide side) => side == GesNetworkSide.Client ? "client" : "server";

        // The projections, beside the store's own, whose handles read the store among several views of its type.
        List<string> ReadBy(GesNetworkStore store)
        {
            var names = new List<string>();
            if (bound.Views(store.Type.Name).Length == 1) return names;
            foreach (var projection in store.Type.Projections)
                if (projection != store.Projection && bound.ReadStore(store.Type.Resolved, projection.Declaration) == store) names.Add(projection.Name);
            return names;
        }

        string Named(GesHandleType handle, string projection) => network.Views(handle.Resolved).Count > 1 ? projection : "";
    }

    private static void Reach(GesSchema schema, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles)
    {
        var key = Key(schema);
        if (reached.ContainsKey(key)) return;
        reached.Add(key, schema);
        foreach (var member in schema.Members) Reach(member, reached, handles);
        foreach (var field in schema.Fields)
            foreach (var type in field.Alternatives) Reach(type, reached, handles);
    }

    private static void Reach(GesSchemaType type, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles)
    {
        if (type.Schema is { } schema) Reach(schema, reached, handles);
        if (type.HandleType is { } handle) Reach(handle, reached, handles);
        foreach (var element in type.Element) Reach(element, reached, handles);
    }

    // A handle type brings its root. Its state stays outside the layout: the wire carries only the identity, and a
    // state, often a document, need not be encodable.
    private static void Reach(GesHandleType handle, SortedDictionary<string, GesSchema> reached, SortedDictionary<string, GesHandleType> handles)
    {
        if (handles.ContainsKey(handle.Name)) return;
        handles.Add(handle.Name, handle);
        if (handle.Root is { } root) Reach(root, reached, handles);
    }

    // The encodings of a handle type's identity, from the nodes of the type on its own: the group, then the id, the version
    // and the part of a type with one. An attached type with a part carries its root's version, whose encoding its root has.
    private static GesLayoutHandle Handle(GesHandleType type)
    {
        var resolved = type.Resolved;
        var nodes = GesSchemaBinder.BindHandle(resolved);
        var handle = new GesLayoutHandle { Name = type.Name, Hash = type.Hash, State = type.StateName, Version = type.Version, Keyed = type.IsKeyed, Model = GesModelHandle.Of(type) };
        if (type.Root is { } root)
        {
            if (type.Part is null) handle.PartlessRoot = root.Name;
            else handle.Root = root.Name;
        }

        var index = 1;
        if (!handle.HasPart) handle.Id = Key(in nodes[index]);
        index = nodes[index].Next;
        if (type.Version == GesHandleVersionKind.Revision && (!handle.HasPart || type.IsKeyed))
        {
            handle.Revision = new GesLayoutEncoding();
            Number(in nodes[index], GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, null, null, handle.Revision);
        }

        if (type.Version != GesHandleVersionKind.None) index = nodes[index].Next;
        if (handle.HasPart) handle.Part = Key(in nodes[index]);
        // An id or part written as a named type keeps its name, as a field's encoding does; a part-less type's is its root's.
        (handle.Part ?? handle.Id)!.Named = type.KeyNamed;
        if (!handle.HasPart && type.IdForm is { } form) IdValues(type, form, handle.Id!);
        return handle;
    }

    // The generation layout of the handle type that declares an id of several values, a part-less type's root, with that id
    // alone; generated TypeScript binds the type from it.
    internal static string IdLayout(GesHandleType type, GesIdForm form)
    {
        while (type.Root is { } root) type = root;
        var nodes = GesSchemaBinder.BindHandle(type.Resolved);
        var id = Key(in nodes[1]);
        id.Named = type.KeyNamed;
        IdValues(type, form, id);
        return GesSchemaLayoutJson.IdLayout(type.Name, id);
    }

    // The form of an id of several values on its Text: the List of a set from the form's nodes, or the record's name and its
    // fields as a type writes them.
    private static void IdValues(GesHandleType type, GesIdForm form, GesLayoutEncoding id)
    {
        if (!form.IsSet)
        {
            var schema = type.Declarations[form.RecordName].Public;
            id.IdRecord = form.RecordName;
            id.IdFields = Fields(schema, schema.Bind(new GesSchemaParameters()));
            return;
        }

        var nodes = form.Nodes;
        var set = new GesLayoutEncoding();
        List(in nodes[0], set);
        ref readonly var element = ref nodes[1];
        var item = new GesLayoutEncoding();
        if (element.Kind == GesSchemaNodeKind.Text)
        {
            item.Kind = GesLayoutKind.Text;
            item.MaxCount = element.MaxCount;
            item.Width = element.Width;
        }
        else if (element.Kind == GesSchemaNodeKind.Tag)
        {
            item.Kind = GesLayoutKind.Tag;
            item.Tags.AddRange(element.Tags!);
            item.TagSet = element.TagSet ?? "";
            item.Width = element.Width;
        }
        else Number(in element, element.ValueKind, element.Unit, null, null, item);

        set.Element = new GesLayoutField { Name = "[]", Path = element.Path, Encoding = item };
        id.IdSet = set;
    }

    private static GesLayoutEncoding Key(in GesSchemaNode node)
    {
        var encoding = new GesLayoutEncoding();
        if (node.Kind == GesSchemaNodeKind.Text)
        {
            encoding.Kind = GesLayoutKind.Text;
            encoding.MaxCount = node.MaxCount;
            encoding.Width = node.Width;
        }
        else Number(in node, GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, null, null, encoding);

        return encoding;
    }

    // A root is bound as a root; a type a root reaches is bound on its own without the root's anchor check, since the anchors
    // its dependent fields look up in enclosing records were checked with the root that reaches it.
    private static GesLayoutType Type(GesSchemaSet set, GesSchema schema, GesSchemaParameters parameters, string messageSuffix, bool root)
    {
        var bound = root ? schema.Bind(parameters) : schema.BindReached(parameters);
        var type = new GesLayoutType
        {
            Name = TypeName(schema, messageSuffix),
            Declared = schema.Name,
            Lookup = set.RootName(schema),
            Source = schema.Declaration.Scope.SourceName,
            Kind = schema.Kind,
            Hash = bound.Hash,
            BindingHash = bound.BindingHash,
            MaxByteCount = bound.MaxByteCount,
            PackedWidth = schema.PackedWidth,
            PackedBits = schema.PackedBits,
            Open = schema.IsOpen
        };
        foreach (var parameter in schema.Parameters) type.BindingHashDepends.Add(parameter.Name);
        var depends = new SortedSet<string>(GesText.ScalarComparer);
        if (schema.Kind == GesSchemaKind.Messages)
        {
            foreach (var member in schema.Members)
            {
                type.Members.Add(TypeName(member, messageSuffix));
                type.MemberNames.Add(member.Name);
            }

            type.MemberWidth = bound.MemberWidth;
            type.Fields = Fields(schema, bound);
            foreach (var field in type.Fields) Collect(field, depends);
            foreach (var member in bound.Members)
                foreach (var field in Fields(member.Schema, member)) Collect(field, depends);
        }
        else
        {
            type.Fields = Fields(schema, bound);
            type.Constants = GesLayoutConstant.Of(schema);
            type.Computed = schema.Declaration.Computed;
            foreach (var field in type.Fields) Collect(field, depends);
            foreach (var tag in schema.Tags) type.Tags.Add(tag);
        }

        type.MaxByteCountDepends.AddRange(depends);
        return type;
    }

    private static List<GesLayoutField> Fields(GesSchema schema, GesBoundSchema bound)
    {
        var fields = new List<GesLayoutField>();
        var index = 0;
        foreach (var info in schema.Fields)
        {
            var field = Field(bound.Nodes, ref index, info.Name, info.Alternatives);
            field.Unlabeled = info.IsUnlabeled;
            field.Default = GesLayoutDefault.Of(info);
            fields.Add(field);
        }

        return fields;
    }

    // The parameters that a width of a binding depends on: those its fields and nested schemas name in their bounds.
    private static void Collect(GesLayoutField field, SortedSet<string> depends)
    {
        var encoding = field.Encoding;
        foreach (var name in encoding.Depends) depends.Add(name);
        if (encoding.Element is { } element) Collect(element, depends);
        foreach (var axis in encoding.Axes) Collect(axis, depends);
        if (encoding.Kind == GesLayoutKind.Failure)
            foreach (var part in encoding.Corners) Collect(part, depends);
        foreach (var alternative in encoding.Alternatives) Collect(alternative, depends);
    }

    // One field from its description and its nodes, which start at `index`; `index` moves past them.
    private static GesLayoutField Field(GesSchemaNode[] nodes, ref int index, string name, GesReadOnlyArray<GesSchemaType> alternatives)
    {
        ref readonly var node = ref nodes[index];
        var field = new GesLayoutField { Name = name, Path = node.Path, Optional = node.Optional, Key = node.Key };
        if (alternatives.Count == 1)
        {
            field.Encoding = Encoding(nodes, ref index, alternatives[0]);
            field.Encoding.Named = alternatives[0].Named;
            return field;
        }

        var union = new GesLayoutEncoding { Kind = GesLayoutKind.Union, Width = node.Width };
        index++;
        var byUnit = GesModelLayoutBuilder.CountsQuantities(alternatives);
        foreach (var alternative in alternatives)
        {
            var path = nodes[index].Path;
            var given = GesSchemaType.AlternativeLabel(alternative.Label, alternative.Kind, alternative.Unit, byUnit);
            var label = given.Length > 0 ? given : path.Substring(path.LastIndexOf(':') + 1).TrimStart('@');
            var encoding = alternative.Kind == GesSchemaTypeKind.Nothing ? Nothing(ref index) : Encoding(nodes, ref index, alternative);
            encoding.Named = alternative.Named;
            union.Alternatives.Add(new GesLayoutField { Name = label, Path = path, Encoding = encoding });
        }

        field.Encoding = union;
        return field;
    }

    private static GesLayoutEncoding Nothing(ref int index)
    {
        index++;
        return new GesLayoutEncoding { Kind = GesLayoutKind.Nothing };
    }

    private static GesLayoutEncoding Encoding(GesSchemaNode[] nodes, ref int index, GesSchemaType type)
    {
        var start = index;
        ref readonly var node = ref nodes[start];
        var encoding = new GesLayoutEncoding();
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean:
                encoding.Kind = GesLayoutKind.Boolean;
                break;
            case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity:
                Number(in node, type.Kind, type.Unit, type.Lower, type.Upper, encoding);
                break;
            case GesSchemaTypeKind.Tag when node.Kind == GesSchemaNodeKind.Tag:
                encoding.Kind = GesLayoutKind.Tag;
                encoding.Tags.AddRange(node.Tags!);
                encoding.TagSet = node.TagSet ?? "";
                encoding.Width = node.Width;
                break;
            case GesSchemaTypeKind.Flags:
                encoding.Kind = GesLayoutKind.Flags;
                encoding.Tags.AddRange(node.Tags!);
                encoding.Width = node.Width;
                break;
            case GesSchemaTypeKind.Bytes:
                encoding.Kind = GesLayoutKind.Bytes;
                encoding.MaxCount = node.MaxCount;
                encoding.Width = node.Width;
                break;
            case GesSchemaTypeKind.Tag or GesSchemaTypeKind.Text:
                encoding.Kind = GesLayoutKind.Text;
                encoding.TagName = node.IsTagText;
                encoding.Untrimmed = type.IsUntrimmed;
                encoding.MaxCount = node.MaxCount;
                encoding.Width = node.Width;
                break;
            case GesSchemaTypeKind.List:
                List(in node, encoding);
                encoding.TextKey = node.KeyedElements && nodes[start + 2].Kind == GesSchemaNodeKind.Text;
                encoding.Depth = type.Depth;
                index++;
                encoding.Element = Field(nodes, ref index, "[]", type.Element);
                return encoding;
            case GesSchemaTypeKind.Dice:
                List(in node, encoding);
                encoding.Dice = true;
                index++;
                var roll = new GesLayoutEncoding();
                Number(in nodes[index], GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, type.Lower, type.Upper, roll);
                encoding.Element = new GesLayoutField { Name = "[]", Path = nodes[index].Path, Encoding = roll };
                index++;
                return encoding;
            case GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector:
                encoding.Kind = type.Kind == GesSchemaTypeKind.Point ? GesLayoutKind.Point : GesLayoutKind.Vector;
                encoding.Unit = UnitName(type.Kind, type.Unit);
                index++;
                Axes(nodes, ref index, start, type, encoding);
                return encoding;
            case GesSchemaTypeKind.Box:
                // Two corners, each a Point of the block's axes.
                encoding.Kind = GesLayoutKind.Box;
                encoding.Unit = UnitName(type.Kind, type.Unit);
                index++;
                encoding.Corners.Add(Corner(nodes, ref index, type));
                encoding.Corners.Add(Corner(nodes, ref index, type));
                return encoding;
            case GesSchemaTypeKind.Disc:
                // The centre, a Point of the block's axes x and y, then the radius, unless the block leaves it out.
                encoding.Kind = GesLayoutKind.Disc;
                encoding.Unit = UnitName(type.Kind, type.Unit);
                var disc = index;
                index++;
                encoding.Corners.Add(Corner(nodes, ref index, type));
                if (index < nodes[disc].Next)
                {
                    var radius = new GesLayoutEncoding();
                    GesSchemaAxisInfo? bounds = null;
                    foreach (var axis in type.Axes)
                        if (axis.Name == "radius") bounds = axis;
                    Number(in nodes[index], GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, bounds?.Lower, bounds?.Upper, radius);
                    encoding.Corners.Add(new GesLayoutField { Name = nodes[index].Name, Path = nodes[index].Path, Encoding = radius });
                    index++;
                }

                return encoding;
            case GesSchemaTypeKind.Poly:
                // A List of Points with the axes x and y.
                List(in node, encoding);
                encoding.Poly = true;
                encoding.Unit = UnitName(type.Kind, type.Unit);
                index++;
                encoding.Element = Corner(nodes, ref index, type);
                return encoding;
            case GesSchemaTypeKind.Handle:
                encoding.Kind = GesLayoutKind.Handle;
                encoding.Handle = type.HandleType!.Name;
                encoding.Versioned = type.IsVersioned;
                encoding.Projection = type.Projection?.Name ?? "";
                index = node.Next;
                return encoding;
            case GesSchemaTypeKind.Map when type.HandleType is { } key:
                // The List node, then each entry's group of the key, a handle, and the value.
                encoding.Kind = GesLayoutKind.HandleMap;
                encoding.Handle = key.Name;
                encoding.MaxCount = node.MaxCount;
                encoding.Width = node.Width;
                index += 2;
                index = nodes[index].Next;
                encoding.Element = Field(nodes, ref index, "[]", type.Element);
                return encoding;
            case GesSchemaTypeKind.Duration:
                // The parts the form holds, each an integer with its range.
                encoding.Kind = GesLayoutKind.Temporal;
                encoding.TemporalKind = type.Kind;
                encoding.DurationForm = type.DurationForm;
                index++;
                while (index < node.Next)
                {
                    var part = new GesLayoutEncoding();
                    Number(in nodes[index], GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, null, null, part);
                    encoding.Corners.Add(new GesLayoutField { Name = nodes[index].Name, Path = nodes[index].Path, Encoding = part });
                    index++;
                }

                return encoding;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                // The count in `width` bits as the index above `lower`.
                encoding.Kind = GesLayoutKind.Temporal;
                encoding.TemporalKind = temporal;
                encoding.Lower = node.Lower;
                encoding.Upper = node.Lower + (long)node.MaxIndex;
                encoding.Range = true;
                encoding.MaxIndex = node.MaxIndex;
                encoding.Width = node.Width;
                break;
            case GesSchemaTypeKind.Reference:
                index = node.Next;
                return Reference(in node, type.Schema!);
            case GesSchemaTypeKind.Failure:
                // The tag of the closed set, or a record of it and the details of the schema that `with` names.
                encoding.Kind = GesLayoutKind.Failure;
                index = node.Next;
                if (type.Schema is null)
                {
                    encoding.Tags.AddRange(node.Tags!);
                    encoding.Width = node.Width;
                    return encoding;
                }

                ref readonly var tag = ref nodes[start + 1];
                var reason = new GesLayoutEncoding { Kind = GesLayoutKind.Tag, Width = tag.Width };
                reason.Tags.AddRange(tag.Tags!);
                encoding.Corners.Add(new GesLayoutField { Name = tag.Name, Path = tag.Path, Encoding = reason });
                ref readonly var details = ref nodes[start + 2];
                encoding.Corners.Add(new GesLayoutField { Name = details.Name, Path = details.Path, Optional = true, Encoding = Reference(in details, type.Schema) });
                return encoding;
            default:
                throw new InvalidOperationException($"A {type.Kind} has no encoding.");
        }

        index++;
        return encoding;
    }

    private static GesLayoutEncoding Reference(in GesSchemaNode node, GesSchema schema)
    {
        var encoding = new GesLayoutEncoding { Kind = GesLayoutKind.Schema, Schema = node.SchemaName };
        var depends = new SortedSet<string>(GesText.ScalarComparer);
        foreach (var parameter in schema.Parameters) depends.Add(parameter.Name);
        encoding.Depends.AddRange(depends);
        return encoding;
    }

    // The axes of a Point, a Box corner or a Poly point, whose group node ends at `group`'s Next.
    private static void Axes(GesSchemaNode[] nodes, ref int index, int group, GesSchemaType type, GesLayoutEncoding encoding)
    {
        for (var axis = 0; axis < 3 && index < nodes[group].Next; axis++)
        {
            ref readonly var axisNode = ref nodes[index];
            var bounds = type.Axes.Count > 0 ? type.Axes[axis] : null;
            var axisEncoding = new GesLayoutEncoding();
            Number(in axisNode, GesSchemaTypeKind.Number, GesQuantityUnit.UnitNone, bounds?.Lower, bounds?.Upper, axisEncoding);
            encoding.Axes.Add(new GesLayoutField { Name = axisNode.Name, Path = axisNode.Path, Encoding = axisEncoding });
            index++;
        }
    }

    private static GesLayoutField Corner(GesSchemaNode[] nodes, ref int index, GesSchemaType type)
    {
        var group = index;
        var corner = new GesLayoutEncoding { Kind = GesLayoutKind.Point, Unit = UnitName(type.Kind, type.Unit) };
        index++;
        Axes(nodes, ref index, group, type, corner);
        return new GesLayoutField { Name = nodes[group].Name, Path = nodes[group].Path, Encoding = corner };
    }

    private static void List(in GesSchemaNode node, GesLayoutEncoding encoding)
    {
        encoding.Kind = GesLayoutKind.List;
        encoding.MaxCount = node.MaxCount;
        encoding.Fixed = node.Fixed;
        encoding.Width = node.Width;
        encoding.Keyed = node.KeyedElements;
        encoding.PositionWidth = node.KeyedElements ? node.PositionWidth : 0;
    }

    private static void Number(in GesSchemaNode node, GesSchemaTypeKind kind, GesQuantityUnit unit, GesSchemaBound? lower, GesSchemaBound? upper, GesLayoutEncoding encoding)
    {
        encoding.Kind = node.Kind switch
        {
            GesSchemaNodeKind.Integer => GesLayoutKind.Integer,
            GesSchemaNodeKind.Quantized => GesLayoutKind.Quantized,
            _ => GesLayoutKind.Float
        };
        encoding.Type = TypeName(kind);
        encoding.Unit = UnitName(kind, unit);
        encoding.Range = node.HasRange;
        encoding.Wrapping = node.Wrapping;
        encoding.Width = node.Width;
        encoding.DeltaRange = node.DeltaRange;
        encoding.DeltaWidth = node.DeltaWidth;
        if (node.Kind is GesSchemaNodeKind.Integer or GesSchemaNodeKind.Quantized)
        {
            encoding.Lower = node.Lower;
            encoding.MaxIndex = node.MaxIndex;
        }

        if (node.Kind == GesSchemaNodeKind.Quantized)
        {
            encoding.Numerator = node.P;
            encoding.TenPower = (long)node.SBinary;
        }

        if (node.Kind == GesSchemaNodeKind.Quantized || (node.Kind == GesSchemaNodeKind.Float && node.HasRange))
        {
            encoding.LowerValue = node.LowerValue;
            encoding.UpperValue = node.UpperValue;
        }

        var depends = new SortedSet<string>(GesText.ScalarComparer);
        if (lower is { IsParameter: true } from) depends.Add(from.Parameter);
        if (upper is { IsParameter: true } to) depends.Add(to.Parameter);
        encoding.Depends.AddRange(depends);
    }

    internal static string TypeName(GesSchemaTypeKind kind) => kind switch
    {
        GesSchemaTypeKind.Number => "Number",
        GesSchemaTypeKind.Quantity => "Quantity",
        GesSchemaTypeKind.Percentage => "Percentage",
        GesSchemaTypeKind.Point => "Point",
        GesSchemaTypeKind.Vector => "Vector",
        _ => kind.ToString()
    };

    // A Percentage holds a fraction, so its literal moves the exponent by two; a Quantity takes the symbol of its unit.
    private static string Literal(GesSchemaTypeKind kind, GesQuantityUnit unit, string value)
    {
        if (value.Length == 0) return "";
        if (kind == GesSchemaTypeKind.Percentage)
        {
            var exponent = value.IndexOf('e');
            return value.Substring(0, exponent + 1) + (long.Parse(value.Substring(exponent + 1), System.Globalization.CultureInfo.InvariantCulture) + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        return kind == GesSchemaTypeKind.Quantity && unit != GesQuantityUnit.UnitNone ? value + unit.ToSuffix() : value;
    }

    internal static string UnitName(GesSchemaTypeKind kind, GesQuantityUnit unit)
        => kind is GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc && unit != GesQuantityUnit.UnitNone ? unit.ToTypeName() : "none";
}
