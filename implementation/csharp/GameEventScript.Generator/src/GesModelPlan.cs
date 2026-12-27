// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// What both model emitters generate: per field its value in language-neutral terms with the names of the nested types it
// declares. A union with a :Nothing alternative becomes a nullable value without it, and a union that then holds one
// alternative becomes that alternative, so that absence reads as null or nil like an optional field.
internal sealed class GesModelPlanField
{
    internal GesModelField Field = new();
    internal string Base = "";
    internal GesModelPlanValue Value = new();

    // Whether the field is the Boolean of a message's tag, which its message carries as the tag rather than an argument.
    internal bool Tag;
}

internal sealed class GesModelPlanValue
{
    internal GesModelKind Kind;
    internal GesModelValue Model = new();

    // The value may be absent: an optional field or a union with a :Nothing alternative.
    internal bool Nullable;

    // The nested type of a closed Tag (its enum), of Flags or of a union; empty for other kinds.
    internal string Nested = "";

    // The named tag set of a closed Tag, whose enum is declared once beside the records, or empty.
    internal string TagSet = "";

    // The named union of a union, whose type is declared once beside the records, or empty.
    internal string Union = "";

    // Whether the value is a named union or part of one: the union's type is declared beside the records, in the namespace
    // Space of another generation that declares it or this one's (null), and the nested types of its alternatives within it,
    // which Holder then names with a dot.
    internal bool InUnion;
    internal string? Space;
    internal string Holder = "";

    // The label of a union alternative, its case or subclass.
    internal string Label = "";
    internal GesModelPlanValue? Element;

    // The key of a Map with handle keys: a handle without its version.
    internal GesModelPlanValue? Key;
    internal List<GesModelPlanValue> Alternatives = [];

    // The owner of a nested type of a record that another generation declares, as a reference prefix that ends with the
    // owner's name and a dot, such as `global::Model.Unit.`; null for a record of this generation.
    internal string? OwnerSpace;

    internal bool ClosedTag => Kind == GesModelKind.Tag && Model.Tags.Count > 0;

    // Whether the nested type is declared once beside the records, for a named tag set or as part of a named union, rather
    // than in its record.
    internal bool Beside => TagSet.Length > 0 || InUnion;

    // Whether a failure has details, and whether the value itself may be a failure, which a plain nothing never is.
    internal bool HasDetails => Kind == GesModelKind.Failure && Alternatives.Count > 1;

    internal bool TakesFailure => Kind == GesModelKind.Failure || (Kind == GesModelKind.Union && Alternatives.Exists(alternative => alternative.Kind == GesModelKind.Failure));

    // Whether the value holds a schema record, also as a List or Map element or a union alternative: its stored value
    // (ToStoredValue) then differs in how it gives that record.
    internal bool HoldsSchema => Kind == GesModelKind.Schema || Element?.HoldsSchema == true || Alternatives.Exists(alternative => alternative.HoldsSchema);
}

internal static partial class GesModelPlanner
{
    // Whether an integer may lie beyond Int32: a bound is missing, names a parameter or lies outside Int32. Generated Swift
    // holds such an integer in an Int64 and every other one in an Int (specs/Schemas.md#integer-types).
    internal static bool WideInteger(GesModelPlanValue value)
        => !(LiteralBound(value.Model.Lower) is { } lower && LiteralBound(value.Model.Upper) is { } upper && lower >= int.MinValue && upper <= int.MaxValue);

    // Whether a let's integer value lies beyond Int32, by the same rule.
    internal static bool WideInteger(string value) => !int.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out _);

    // A bound that is a canonical decimal, not a parameter's name.
    internal static double? LiteralBound(string? bound)
        => bound is { Length: > 0 } && (bound[0] == '-' || bound[0] is >= '0' and <= '9')
            && double.TryParse(bound, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;

    // The named tag sets the types use, in order of first use, with their members.
    internal static List<(string Name, List<string> Tags)> TagSets(GesModelLayout layout)
    {
        var sets = new List<(string Name, List<string> Tags)>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types)
            foreach (var field in Fields(type)) TagSets(field.Value, sets, seen);
        return sets;
    }

    private static void TagSets(GesModelPlanValue value, List<(string Name, List<string> Tags)> sets, HashSet<string> seen)
    {
        if (value.TagSet.Length > 0 && seen.Add(value.TagSet)) sets.Add((value.TagSet, value.Model.Tags));
        if (value.Element is not null) TagSets(value.Element, sets, seen);
        foreach (var alternative in value.Alternatives) TagSets(alternative, sets, seen);
    }

    // The named unions the types use, in order of first use, each as the value of its first use.
    internal static List<GesModelPlanValue> Unions(GesModelLayout layout)
    {
        var unions = new List<GesModelPlanValue>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types)
            foreach (var field in Fields(type)) Unions(field.Value, unions, seen);
        return unions;
    }

    private static void Unions(GesModelPlanValue value, List<GesModelPlanValue> unions, HashSet<string> seen)
    {
        if (value.Union.Length > 0 && seen.Add(value.Union)) unions.Add(value);
        if (value.Element is not null) Unions(value.Element, unions, seen);
        foreach (var alternative in value.Alternatives) Unions(alternative, unions, seen);
    }

    // The nested types that the alternatives of a named union declare within its type, but no named tag set or other named
    // union, each with the alternative that declares it.
    internal static List<(string Name, string Origin)> UnionTypes(GesModelPlanValue union)
    {
        var names = new List<(string, string)>();
        foreach (var alternative in union.Alternatives) UnionTypes(alternative, names, alternative.Label);
        return names;
    }

    private static void UnionTypes(GesModelPlanValue value, List<(string, string)> names, string alternative)
    {
        if (value.Union.Length > 0) return;
        if (value.Nested.Length > 0 && value.TagSet.Length == 0) names.Add((value.Nested, GesSchemaPlanner.NestedTypeOrigin + "of the alternative " + alternative));
        if (value.Element is not null) UnionTypes(value.Element, names, alternative);
        foreach (var inner in value.Alternatives) UnionTypes(inner, names, alternative);
    }

    // The name of the conversion functions of a closed Tag, Flags or union: per owner, or once for a named tag set and for a
    // named union and the types within it.
    internal static string ConversionName(string owner, GesModelPlanValue value)
        => value.TagSet.Length > 0 ? value.TagSet : value.InUnion ? value.Holder.Replace(".", "") + value.Nested : owner + value.Nested;

    // The closed Tags of the types, once per enum by their conversion name, each with the type that holds it: generated values
    // take their tags from one table of checked values per enum instead of checking a name per conversion.
    internal static List<(string Owner, GesModelPlanValue Value)> ClosedTags(GesModelLayout layout)
    {
        var tags = new List<(string, GesModelPlanValue)>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types)
            foreach (var field in Fields(type)) ClosedTags(type.Name, field.Value, tags, seen);
        return tags;
    }

    private static void ClosedTags(string owner, GesModelPlanValue value, List<(string, GesModelPlanValue)> tags, HashSet<string> seen)
    {
        if (value.ClosedTag && seen.Add(ConversionName(owner, value))) tags.Add((owner, value));
        if (value.Element is not null) ClosedTags(owner, value.Element, tags, seen);
        foreach (var alternative in value.Alternatives) ClosedTags(owner, alternative, tags, seen);
    }

    // The schemas whose records the generated values give as lazy Records (specs/Schemas.md#lazy-model-values): every record
    // schema that this generation declares, whose ToGesValue gives one, and each schema of another generation that an argument or
    // parameter holds directly and that has no computed fields, which this generation could not evaluate.
    internal static HashSet<string> LazyRecords(GesModelLayout layout)
    {
        var lazy = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types)
        {
            if (type.Kind == GesSchemaKind.Schema)
            {
                if (!type.Shared) lazy.Add(type.Name);
                continue;
            }

            foreach (var field in Fields(type))
                if (!field.Tag && field.Value.Kind == GesModelKind.Schema && layout.Type(field.Value.Model.Schema) is { Kind: GesSchemaKind.Schema, Shared: true, Computed.Length: 0 } record)
                    lazy.Add(record.Name);
        }

        return lazy;
    }

    // How a lazy Record's source gives a field: a Boolean, Number or closed Tag converts on each read from the snapshot's
    // native value (Scalar); every other value converts once with the snapshot and is held, as a plain value, a handle, or a
    // value that may hold others (Nested).
    internal enum SourceField
    {
        Scalar,
        Plain,
        Handle,
        Nested,
    }

    internal static SourceField SourceKind(GesModelPlanValue value) => value.Kind switch
    {
        GesModelKind.Boolean or GesModelKind.Number => SourceField.Scalar,
        GesModelKind.Tag when value.ClosedTag => SourceField.Scalar,
        GesModelKind.Tag or GesModelKind.Text or GesModelKind.Bytes or GesModelKind.Dice or GesModelKind.Point or GesModelKind.Vector or GesModelKind.Temporal => SourceField.Plain,
        GesModelKind.Handle => SourceField.Handle,
        _ => SourceField.Nested,
    };

    // The runtime's field kind of a source field.
    internal static string SourceKindName(GesModelPlanValue value) => SourceKind(value) switch
    {
        SourceField.Handle => "Handle",
        SourceField.Nested => "Nested",
        _ => "Plain",
    };

    // The runtime's field kind of a computed field that a lazy Record's source evaluates and holds with its snapshot: a Box,
    // Disc or Poly may hold others, every other result is plain.
    internal static string ComputedKindName(GesResolvedComputed field)
        => field.Type is GesComputedType.Box or GesComputedType.Disc or GesComputedType.Poly ? "Nested" : "Plain";

    // The translator of a model layout's computed fields: paths read the fields of model types, with optional chaining
    // through optional fields, and a computed field through its property or exact value.
    internal static GesComputedEmitter Computed(GesModelLayout layout, string helper, bool swift)
        => new(swift, helper, new ModelAccess(layout, swift, null));

    // TypeScript models hold an absent optional field as undefined: a path tests it and then asserts it, as TypeScript wire
    // records do, and members start at `this`. An integer is a bigint where `big` says so.
    internal static GesComputedEmitter ComputedTypeScript(GesModelLayout layout, string helper, System.Func<GesModelPlanValue, bool> big)
        => new(false, helper, new ModelAccess(layout, true, big), typescript: true);

    private sealed class ModelAccess(GesModelLayout layout, bool swift, System.Func<GesModelPlanValue, bool>? big) : IGesComputedAccess
    {
        public GesComputedReach Reach(string root, string owner, string[] path)
        {
            var reach = new GesComputedReach { Text = big is not null && root.Length == 0 ? "this" : root };
            var type = owner.Length > 0 ? layout.Type(owner) : null;
            GesModelPlanValue? value = null;
            for (var step = 0; step < path.Length; step++)
            {
                var name = path[step];
                var separator = reach.Text.Length == 0 ? "" : reach.Nullable ? "?." : ".";
                var field = Fields(type!).Find(candidate => candidate.Field.Name == name);
                if (field is null)
                {
                    reach.ComputedOwner = type!.Name;
                    reach.ComputedName = name;
                    if (reach.Nullable) reach.Text += "?";
                    return reach;
                }

                if (big is not null)
                {
                    var member = (reach.Text.Length == 0 ? "" : reach.Text + ".") + Member(field.Base);
                    if (field.Value.Nullable) reach.Conditions.Add((step, member + " !== undefined"));
                    reach.Text = field.Value.Nullable ? member + "!" : member;
                }
                else
                {
                    reach.Text += separator + Member(field.Base);
                    reach.Nullable |= field.Value.Nullable;
                    reach.Chained = reach.Nullable && !field.Value.Nullable;
                }

                value = field.Value;
                type = value.Kind == GesModelKind.Schema ? layout.Type(value.Model.Schema) : null;
            }

            if (value is not null) Declare(value, reach);
            return reach;
        }

        public GesComputedReach Element(string root, string owner, string[] path)
        {
            var reach = new GesComputedReach { Text = root };
            Declare(Value(owner, path).Element!, reach);
            return reach;
        }

        private void Declare(GesModelPlanValue value, GesComputedReach reach)
        {
            DeclareRange(value, reach);
            reach.Big = big is not null && value.Model.Integer && big(value);
        }

        public string ElementOwner(string owner, string[] path)
        {
            var element = Value(owner, path).Element!;
            return element.Kind == GesModelKind.Schema ? element.Model.Schema : "";
        }

        public GesResolvedComputed[] Computed(string owner) => layout.Type(owner).Computed;

        public bool NarrowIntegers => true;

        // Swift models hold a closed Tag in a String enum and TypeScript as its name; C# in an enum of its index.
        public bool TagNames => swift;

        // The declared range of a number, where its bounds are literals, and the largest count of a list.
        private static void DeclareRange(GesModelPlanValue value, GesComputedReach reach)
        {
            var model = value.Model;
            reach.Integer = model.Integer;
            if (model.Integer)
            {
                reach.Lower = long.MinValue;
                reach.Upper = long.MaxValue;
            }

            if (LiteralBound(model.Lower) is { } lower) reach.Lower = lower;
            if (LiteralBound(model.Upper) is { } upper) reach.Upper = upper;
            if (value.Kind == GesModelKind.List && model.Max is { } max) reach.MaxCount = max;
        }

        private GesModelPlanValue Value(string owner, string[] path)
        {
            var type = layout.Type(owner);
            GesModelPlanValue? value = null;
            foreach (var name in path)
            {
                value = name.Length == 0 ? value!.Element! : Fields(type).Find(candidate => candidate.Field.Name == name)!.Value;
                if (value.Kind == GesModelKind.Schema) type = layout.Type(value.Model.Schema);
            }

            return value!;
        }

        private string Member(string pascal)
        {
            if (!swift) return pascal;
            var camel = GesSchemaPlanner.Camel(pascal);
            return big is null && GesSwiftEmitter.Keywords.Contains(camel) ? "`" + camel + "`" : camel;
        }
    }

    internal static List<GesModelPlanField> Fields(GesModelType type)
    {
        var fields = new List<GesModelPlanField>();
        foreach (var field in type.Fields)
        {
            var pascal = GesSchemaPlanner.Pascal(field.Name);
            var member = pascal == type.Name || field.Renamed ? pascal + "Value" : pascal;
            var value = Value(field.Value, member, "", type.Space is { } space ? space + type.Name + "." : null);
            value.Nullable |= field.Optional;
            fields.Add(new GesModelPlanField { Field = field, Base = member, Value = value });
        }

        // A message holds a Boolean per tag after its arguments, false unless given.
        foreach (var tag in type.Tags)
        {
            var field = new GesModelField { Name = tag, Path = "#" + tag, Default = new GesLayoutDefault { Kind = GesSchemaDefaultKind.Boolean }, Value = new GesModelValue { Kind = GesModelKind.Boolean } };
            fields.Add(new GesModelPlanField { Field = field, Base = GesSchemaPlanner.Pascal(tag), Value = new GesModelPlanValue { Kind = GesModelKind.Boolean, Model = field.Value }, Tag = true });
        }

        return fields;
    }

    // The member of an open schema's model that keeps the fields other sources add, in the form of a free Map that is empty by
    // default (specs/Schemas.md#added-fields); the last of the model's members and constructor parameters.
    internal const string AddedName = "addedFields";

    private static GesModelPlanField Added()
    {
        var model = new GesModelValue { Kind = GesModelKind.Map };
        var field = new GesModelField { Name = AddedName, Path = AddedName, Default = new GesLayoutDefault { Kind = GesSchemaDefaultKind.Empty }, Value = model };
        return new GesModelPlanField { Field = field, Base = "AddedFields", Value = new GesModelPlanValue { Kind = GesModelKind.Map, Model = model } };
    }

    // The members that hold a model's data: its fields and, of an open schema, the added ones.
    internal static List<GesModelPlanField> Members(GesModelType type, List<GesModelPlanField> fields) => type.Open ? [.. fields, Added()] : fields;

    // Whether a type is an open schema or holds one at any depth, so that a schema set given to its readers can matter.
    internal static bool ReachesOpen(GesModelLayout layout, string name) => ReachesOpen(layout, layout.Type(name), new HashSet<string>(System.StringComparer.Ordinal));

    private static bool ReachesOpen(GesModelLayout layout, GesModelType type, HashSet<string> seen)
        => type.Open || (seen.Add(type.Name)
            && (type.Fields.Exists(field => ReachesOpen(layout, field.Value, seen)) || type.Members.Exists(member => ReachesOpen(layout, layout.Type(layout.MemberType(member)), seen))));

    private static bool ReachesOpen(GesModelLayout layout, GesModelValue value, HashSet<string> seen)
        => (value.Kind == GesModelKind.Schema && value.Schema.Length > 0 && ReachesOpen(layout, layout.Type(value.Schema), seen))
        || (value.Element is { } element && ReachesOpen(layout, element.Value, seen))
        || value.Alternatives.Exists(alternative => ReachesOpen(layout, alternative.Value, seen));

    // The indexes of a schema's optional fields, which its GES value leaves out while they are absent, as the host keeps a
    // state; empty for sets and messages, whose arguments stay in place.
    internal static List<int> Absentable(GesModelType type, List<GesModelPlanField> fields)
    {
        var indexes = new List<int>();
        if (type.Kind != GesSchemaKind.Schema) return indexes;
        for (var index = 0; index < fields.Count; index++)
            if (fields[index].Field.Optional && !fields[index].Tag) indexes.Add(index);
        return indexes;
    }

    // The canonical order of the eager Record of a schema (Doctrine-2 R5), computed once at generation so that the runtime
    // takes the keys without sorting: for each position the index of its name in names, by Unicode scalars.
    internal static int[] CanonicalOrder(List<string> names)
    {
        var order = new int[names.Count];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        System.Array.Sort(names.ToArray(), order, GesText.ScalarComparer);
        return order;
    }

    // Whether the canonical order keeps the declared order.
    internal static bool Declared(int[] order)
    {
        for (var index = 0; index < order.Length; index++)
            if (order[index] != index) return false;
        return true;
    }

    // For each index of a name its canonical position.
    internal static int[] Positions(int[] order)
    {
        var positions = new int[order.Length];
        for (var position = 0; position < order.Length; position++) positions[order[position]] = position;
        return positions;
    }

    // The canonical positions of the given indexes in ascending order, as Present walks them.
    internal static List<int> Positioned(List<int> indexes, int[] positions)
    {
        var result = indexes.ConvertAll(index => positions[index]);
        result.Sort();
        return result;
    }

    // The indexes of a schema's fields that may give nothing although the schema keeps them in its GES value as a Nothing entry,
    // which a lazy Record cannot hold: a record whose such field gives nothing converts to the eager Record.
    internal static List<int> NothingEntries(GesModelType type, List<GesModelPlanField> fields)
    {
        var indexes = new List<int>();
        var absentable = Absentable(type, fields);
        for (var index = 0; index < fields.Count; index++)
            if (fields[index].Value.Nullable && !absentable.Contains(index)) indexes.Add(index);
        return indexes;
    }

    // Whether a schema's ToGesValue checks its lazy Record's snapshot before it gives it: a computed field or a field that may
    // keep a Nothing entry may need the eager Record.
    internal static bool ChecksLazy(GesModelType type) => type.Computed.Length > 0 || NothingEntries(type, Fields(type)).Count > 0;

    private static void Within(GesModelPlanValue value, (string? Space, string Holder)? within)
    {
        if (within is not { } union) return;
        value.InUnion = true;
        value.Space = union.Space;
        value.Holder = union.Holder;
        value.OwnerSpace = null;
    }

    private static GesModelPlanValue Value(GesModelValue model, string name, string label, string? owner, (string? Space, string Holder)? within = null)
    {
        if (model.Kind == GesModelKind.Union)
        {
            var present = model.Alternatives.FindAll(alternative => alternative.Value.Kind != GesModelKind.Nothing);
            var nullable = present.Count < model.Alternatives.Count;
            if (present.Count == 1)
            {
                var single = Value(present[0].Value, name, label, owner, within);
                single.Nullable = true;
                return single;
            }

            // A named union is its own type, the same in every field, and holds the types of its alternatives.
            var named = model.Union.Length > 0;
            var union = new GesModelPlanValue { Kind = GesModelKind.Union, Model = model, Nullable = nullable, Nested = named ? model.Union : name + "Alternative", Union = model.Union, Label = label, OwnerSpace = owner };
            Within(union, named ? (model.Space, "") : within);
            if (named)
            {
                name = "";
                within = (model.Space, model.Union + ".");
            }

            foreach (var alternative in present) union.Alternatives.Add(Value(alternative.Value, name + GesSchemaPlanner.Pascal(alternative.Name), GesSchemaPlanner.Pascal(alternative.Name), owner, within));
            return union;
        }

        var value = new GesModelPlanValue { Kind = model.Kind, Model = model, Label = label, OwnerSpace = owner };
        Within(value, within);
        if (value.ClosedTag)
        {
            value.TagSet = model.TagSet;
            value.Nested = model.TagSet.Length > 0 ? model.TagSet : name + "Tag";
        }

        if (model.Kind == GesModelKind.Failure)
        {
            value.Alternatives.Add(Value(model.Alternatives[0].Value, name, "", owner, within));
            if (model.Alternatives.Count > 1)
            {
                var details = Value(model.Alternatives[1].Value, name + "Details", "", owner, within);
                details.Nullable = true;
                value.Alternatives.Add(details);
            }
        }

        if (model.Kind == GesModelKind.Flags) value.Nested = name + "Flags";
        if (model.Kind == GesModelKind.List) value.Element = Value(model.Element!.Value, name + "Item", "", owner, within);
        if (model.Kind == GesModelKind.HandleMap)
        {
            value.Element = Value(model.Element!.Value, name + "Item", "", owner, within);
            var key = new GesModelValue { Kind = GesModelKind.Handle, Handle = model.Handle, Space = model.Space };
            value.Key = new GesModelPlanValue { Kind = GesModelKind.Handle, Model = key };
        }

        return value;
    }

    // The model type of a handle type: `@Drone` becomes `DroneHandle`.
    internal static string HandleName(string handle) => handle + "Handle";

    // The types in an order where each comes after the types it holds, for registration: by name, depth first.
    // The protocol (Swift) or interface (C#) of a schema that types take with `with`: an abstract schema's own name in Swift,
    // since no type takes it, `<Name>Fields` beside a type of that name, and `I<Name>` in C#.
    internal static string ProtocolName(GesModelLayout layout, string name, bool swift)
        => !swift ? "I" + name : layout.Protocols.Find(protocol => protocol.Name == name)!.Abstract ? name : name + "Fields";

    // A protocol's name as a reference: in the namespace of another generation that declares it.
    internal static string ProtocolReference(GesModelLayout layout, string name, bool swift)
        => layout.Protocols.Find(protocol => protocol.Name == name)!.Space + ProtocolName(layout, name, swift);

    // The protocols a type adopts: those of the schemas it takes unchanged and, for a plain schema that others take, its own.
    internal static List<string> Adopted(GesModelLayout layout, GesModelType type, bool swift)
    {
        var adopted = type.Takes.ConvertAll(name => ProtocolReference(layout, name, swift));
        if (layout.Protocols.Exists(protocol => protocol.Name == type.Name)) adopted.Add(ProtocolReference(layout, type.Name, swift));
        return adopted;
    }

    // The names declared beside the records, which a record's nested type must not hide.
    internal static HashSet<string> TopLevel(GesModelLayout layout, bool swift)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types) names.Add(type.Name);
        foreach (var (name, _) in TagSets(layout)) names.Add(name);
        foreach (var union in Unions(layout)) names.Add(union.Union);
        foreach (var protocol in layout.Protocols) names.Add(ProtocolName(layout, protocol.Name, swift));
        foreach (var handle in layout.Handles) names.Add(HandleName(handle.Name));
        return names;
    }

    // Protocol names must not meet a type or tag set of the file.
    internal static void CheckProtocols(GesModelLayout layout, bool swift)
    {
        var names = new List<(string, string)>();
        foreach (var type in layout.Types) names.Add((type.Name, "the type " + type.Name));
        foreach (var (name, _) in TagSets(layout)) names.Add((name, "the tag set " + name));
        foreach (var union in Unions(layout)) names.Add((union.Union, "the union " + union.Union));
        foreach (var protocol in layout.Protocols) names.Add((ProtocolName(layout, protocol.Name, swift), "the protocol of " + protocol.Name));
        foreach (var handle in layout.Handles) names.Add((HandleName(handle.Name), "the handle type @" + handle.Name));
        GesSchemaPlanner.Unique("the generated file", names);
    }

    // The values class holds a decoder per schema record, named after it, and per closed Tag, Flags and union, named by
    // ConversionName; two of one name, such as a record `ReachList` with a union field `item` beside the union in the List
    // alternative of a named union :Reach, would meet there. A named tag set or union and the types within it are one decoder
    // however many fields use them, so they count once per origin, and two of them with one name collide too. The rule is
    // the same for both languages and follows the C# decoders: generated Swift reads a closed Tag without one, yet a
    // collision of it is rejected there as well, so that one schema set generates in both or in neither.
    internal static void CheckDecoders(GesModelLayout layout)
    {
        var names = new List<(string, string)>();
        var beside = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types)
            if (type.Kind == GesSchemaKind.Schema) names.Add((type.Name, "the decoder of the record " + type.Name));
        foreach (var type in layout.Types)
            foreach (var field in Fields(type)) Decoders(type.Name, field.Value, names, beside);
        GesSchemaPlanner.Unique("the value conversions", names);
    }

    private static void Decoders(string owner, GesModelPlanValue value, List<(string, string)> names, HashSet<string> beside)
    {
        if (value.Kind is GesModelKind.Union or GesModelKind.Flags || value.ClosedTag)
        {
            var name = ConversionName(owner, value);
            var origin = value.TagSet.Length > 0 ? "the tag set " + value.TagSet : value.InUnion ? value.Holder + value.Nested : owner + "." + value.Nested;
            if (!value.Beside || beside.Add(origin)) names.Add((name, "the decoder of " + origin));
        }

        if (value.Element is not null) Decoders(owner, value.Element, names, beside);
        foreach (var alternative in value.Alternatives) Decoders(owner, alternative, names, beside);
    }

    // The order in which a record's fields are read: declared order, except that a field defaulting to a sibling follows it.
    internal static List<int> ReadOrder(List<GesModelPlanField> fields)
    {
        var order = new List<int>();
        for (var index = 0; index < fields.Count; index++) Place(fields, index, order);
        return order;
    }

    private static void Place(List<GesModelPlanField> fields, int index, List<int> order)
    {
        if (order.Contains(index)) return;
        if (Sibling(fields, fields[index]) is { } sibling) Place(fields, sibling, order);
        order.Add(index);
    }

    // The optional fields that default to a sibling: an initializer takes nil or null for the sibling's value, so reading sets
    // them afterwards, and a value that leaves them out or gives nothing keeps what it says.
    internal static List<int> Kept(List<GesModelPlanField> fields)
    {
        var kept = new List<int>();
        for (var index = 0; index < fields.Count; index++)
            if (fields[index].Value.Nullable && Sibling(fields, fields[index]) is not null) kept.Add(index);
        return kept;
    }

    // The sibling a field defaults to, or null.
    internal static int? Sibling(List<GesModelPlanField> fields, GesModelPlanField field)
        => field.Field.Default is { Kind: GesSchemaDefaultKind.Field } fallback ? fields.FindIndex(candidate => candidate.Field.Name == fallback.Value) : null;

    // Whether a literal default fills a fixed List: it is the default of each of its elements.
    internal static bool Fill(GesModelPlanValue value, GesLayoutDefault? fallback)
        => value.Kind == GesModelKind.List && value.Model.Fixed && fallback is { Kind: not (GesSchemaDefaultKind.Field or GesSchemaDefaultKind.Empty) };

    // The number of a numeric default as a literal: whole digits for an integer field, otherwise a floating literal.
    internal static string Number(GesModelPlanValue value, GesLayoutDefault fallback)
    {
        var e = fallback.Value.IndexOf('e');
        var significand = long.Parse(fallback.Value.Substring(0, e), System.Globalization.CultureInfo.InvariantCulture);
        var exponent = int.Parse(fallback.Value.Substring(e + 1), System.Globalization.CultureInfo.InvariantCulture);
        if (!value.Model.Integer) return GesSchemaPlanner.Decimal(significand, exponent);
        for (var power = 0; power < exponent; power++) significand *= 10;
        return significand.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static List<GesModelType> DependencyOrder(GesModelLayout layout)
    {
        var ordered = new List<GesModelType>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in layout.Types) Visit(layout, type, seen, ordered);
        return ordered;
    }

    private static void Visit(GesModelLayout layout, GesModelType type, HashSet<string> seen, List<GesModelType> ordered)
    {
        if (!seen.Add(type.Name)) return;
        foreach (var field in type.Fields) References(layout, field.Value, seen, ordered);
        ordered.Add(type);
    }

    private static void References(GesModelLayout layout, GesModelValue value, HashSet<string> seen, List<GesModelType> ordered)
    {
        if (value.Kind == GesModelKind.Schema) Visit(layout, layout.Type(value.Schema), seen, ordered);
        if (value.Element is not null) References(layout, value.Element.Value, seen, ordered);
        foreach (var alternative in value.Alternatives) References(layout, alternative.Value, seen, ordered);
    }

    // The type that reads a document of any root of a generation: Document within a namespace, which qualifies it, and
    // ModelDocument without one, where Document would collide too easily. It must not take the name of a generated type.
    internal static string DocumentType(GesModelLayout layout, List<string> space)
    {
        var name = space.Count > 0 ? "Document" : "ModelDocument";
        if (layout.Types.Exists(type => type.Name == name) || layout.Protocols.Exists(protocol => protocol.Name == name) || TagSets(layout).Exists(set => set.Name == name) || Unions(layout).Exists(union => union.Union == name) || layout.Handles.Exists(handle => HandleName(handle.Name) == name))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The document type '{name}' takes the name of a generated type; choose another namespace.");
        return name;
    }

    // Whether a field holds free data, a Map or an untyped List, whose comparisons and conversions the support class then holds.
    internal static bool UsesData(GesModelLayout layout) => layout.Types.Exists(type => type.Fields.Exists(field => UsesData(field.Value)));

    private static bool UsesData(GesModelValue value)
        => value.Kind is GesModelKind.Map or GesModelKind.Values || (value.Element is { } element && UsesData(element.Value)) || value.Alternatives.Exists(alternative => UsesData(alternative.Value));

    // Whether a model holds a type value, a handler, a handler set or a dependent value, whose conversions the support class
    // then holds.
    internal static bool UsesTypeValues(GesModelLayout layout) => layout.Types.Exists(type => type.Fields.Exists(field => UsesTypeValues(field.Value)));

    private static bool UsesTypeValues(GesModelValue value)
        => value.Kind is GesModelKind.TypeValue or GesModelKind.Handler or GesModelKind.HandlerSet or GesModelKind.Dependent
        || (value.Element is { } element && UsesTypeValues(element.Value))
        || value.Alternatives.Exists(alternative => UsesTypeValues(alternative.Value));

    // Whether a model holds a failure, whose conversions the support class then holds.
    internal static bool UsesFailures(GesModelLayout layout) => layout.Types.Exists(type => type.Fields.Exists(field => UsesFailures(field.Value)));

    private static bool UsesFailures(GesModelValue value)
        => value.Kind == GesModelKind.Failure || (value.Element is { } element && UsesFailures(element.Value)) || value.Alternatives.Exists(alternative => UsesFailures(alternative.Value));

    // Whether a model holds a Map with handle keys, whose comparisons and conversions the support class then holds.
    internal static bool UsesHandleMaps(GesModelLayout layout) => layout.Types.Exists(type => type.Fields.Exists(field => UsesHandleMaps(field.Value)));

    private static bool UsesHandleMaps(GesModelValue value)
        => value.Kind == GesModelKind.HandleMap || (value.Element is { } element && UsesHandleMaps(element.Value)) || value.Alternatives.Exists(alternative => UsesHandleMaps(alternative.Value));

    // Whether a model holds a Box, a Poly or a Disc, whose conversions the support class then offers.
    internal static bool UsesGeometry(GesModelLayout layout) => layout.Types.Exists(type => type.Fields.Exists(field => UsesGeometry(field.Value)));

    private static bool UsesGeometry(GesModelValue value)
        => value.Kind is GesModelKind.Box or GesModelKind.Poly or GesModelKind.Disc || (value.Element is { } element && UsesGeometry(element.Value)) || value.Alternatives.Exists(alternative => UsesGeometry(alternative.Value));

    // The type a script sees for a field: a built-in kind with its unit, or a type name; a union keeps its value as `Value`.
    internal static (string? Kind, string Unit, string? TypeName) Declared(GesModelPlanValue value) => value.Kind switch
    {
        GesModelKind.Boolean => ("Boolean", "none", null),
        GesModelKind.Number when value.Model.Type == "Percentage" => ("Percentage", "none", null),
        GesModelKind.Number => ("Float", value.Model.Unit, null),
        GesModelKind.Text => ("Text", "none", null),
        GesModelKind.Bytes => ("Bytes", "none", null),
        GesModelKind.Tag => ("Tag", "none", null),
        GesModelKind.Flags => ("Map", "none", null),
        GesModelKind.List or GesModelKind.Values => ("List", "none", null),
        GesModelKind.Map or GesModelKind.HandleMap => ("Map", "none", null),
        GesModelKind.Dice => ("Dice", "none", null),
        GesModelKind.TypeValue => ("Type", "none", null),
        GesModelKind.Handler => ("Handler", "none", null),
        GesModelKind.HandlerSet => ("HandlerSet", "none", null),
        GesModelKind.Point => ("Point", value.Model.Unit, null),
        GesModelKind.Vector => ("Vector", value.Model.Unit, null),
        GesModelKind.Box => (null, "none", "Box"),
        GesModelKind.Poly => (null, "none", "Poly"),
        GesModelKind.Disc => (null, "none", "Disc"),
        GesModelKind.Schema => (null, "none", value.Model.Schema),
        GesModelKind.Temporal => (value.Model.Temporal.ToString(), "none", null),
        _ => (null, "none", "Value")
    };

    // The declaration as a reader would write it, for documentation: `:Quantity(meter) between 0 and worldWidth step 0.01`.
    internal static string Describe(GesModelLayout layout, GesModelField field)
    {
        var text = new StringBuilder();
        Describe(field.Value, text);
        if (field.Optional) text.Append(" optional");
        if (field.Key) text.Append(" key");
        if (field.Default is { } fallback) text.Append(" default ").Append(DescribeDefault(layout, field.Value, fallback));
        return text.ToString();
    }

    // A default as a reader would write it, numbers in base units: `0.9`, `90%`, `#rear`, `[efficiency: 90%]`.
    private static string DescribeDefault(GesModelLayout layout, GesModelValue value, GesLayoutDefault fallback)
    {
        switch (fallback.Kind)
        {
            case GesSchemaDefaultKind.Number: return Decimal(fallback.Value, value.Type == "Percentage" ? 2 : 0);
            case GesSchemaDefaultKind.Boolean: return fallback.Boolean ? "true" : "false";
            case GesSchemaDefaultKind.Tag: return "#" + fallback.Value;
            case GesSchemaDefaultKind.Text: return value.Kind == GesModelKind.Temporal ? "'" + fallback.Value + "'" : DescribeText(fallback.Value);
            case GesSchemaDefaultKind.Empty: return value.Kind == GesModelKind.Map ? "[:]" : "[]";
            case GesSchemaDefaultKind.Record:
                if (fallback.Entries.Count == 0) return "[:]";
                var fields = layout.Type(value.Schema).Fields;
                var entries = fallback.Entries.ConvertAll(entry => entry.Name + ": " + DescribeDefault(layout, fields.Find(field => field.Name == entry.Name)!.Value, entry.Value));
                return "[" + string.Join(", ", entries) + "]";
            default: return fallback.Value;
        }
    }

    // A text default as GES writes it, in double quotes with `"` doubled; a control character or a line or paragraph separator,
    // which would end a generated comment line, is written `\u{XXXX}` instead.
    private static string DescribeText(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (var c in text)
        {
            if (c == '"') builder.Append("\"\"");
            else if (c < 0x20 || c is >= (char)0x7F and <= (char)0x9F or '\u2028' or '\u2029') builder.Append("\\u{").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
            else builder.Append(c);
        }

        return builder.Append('"').ToString();
    }

    // The fields of the record's schema that a record default names, with their values, in field order.
    internal static List<(GesModelPlanField Field, GesLayoutDefault Value)> Entries(GesModelLayout layout, GesModelPlanValue value, GesLayoutDefault fallback)
    {
        var fields = Fields(layout.Type(value.Model.Schema));
        return fallback.Entries.ConvertAll(entry => (fields.Find(field => field.Field.Name == entry.Name)!, entry.Value));
    }

    private static void Describe(GesModelValue value, StringBuilder text)
    {
        switch (value.Kind)
        {
            case GesModelKind.Boolean:
                text.Append(":Boolean");
                break;
            case GesModelKind.Number:
                text.Append(':').Append(value.Type);
                if (value.Type == "Quantity") text.Append('(').Append(value.Unit).Append(')');
                if (value.Integer) text.Append(" integer");
                var shift = value.Type == "Percentage" ? 2 : 0;
                if (value.Lower is not null) text.Append(value.Wrapping ? " wrapping" : "").Append(" between ").Append(Decimal(value.Lower, shift)).Append(" and ").Append(Decimal(value.Upper!, shift));
                if (value.Step is not null) text.Append(" step ").Append(Decimal(value.Step, shift));
                break;
            case GesModelKind.Tag:
                text.Append(":Tag");
                if (value.Tags.Count > 0) text.Append("(#").Append(string.Join(", #", value.Tags)).Append(')');
                else if (value.Max is { } tagMax) text.Append(" max ").Append(tagMax);
                text.Append(value.Constraint);
                break;
            case GesModelKind.Flags:
                text.Append(":Flags(#").Append(string.Join(", #", value.Tags)).Append(')');
                break;
            case GesModelKind.Text:
                text.Append(":Text");
                if (value.Max is { } textMax) text.Append(" max ").Append(textMax);
                text.Append(value.Constraint);
                break;
            case GesModelKind.TypeValue:
                text.Append(":Type").Append(value.Constraint);
                break;
            case GesModelKind.Handler:
                text.Append(":Handler").Append(value.Constraint);
                break;
            case GesModelKind.HandlerSet:
                text.Append(":HandlerSet");
                break;
            case GesModelKind.Dependent:
                text.Append(value.Constraint);
                break;
            case GesModelKind.Bytes:
                text.Append(":Bytes");
                if (value.Max is { } bytesMax) text.Append(" max ").Append(bytesMax);
                break;
            case GesModelKind.List:
                text.Append(":List(");
                Describe(value.Element!.Value, text);
                text.Append(')');
                if (value.Max is { } listMax) text.Append(value.Fixed ? " exactly " : " max ").Append(listMax);
                if (value.Depth > 0) text.Append(" depth ").Append(value.Depth);
                text.Append(value.Constraint);
                break;
            case GesModelKind.Values:
                text.Append(":List");
                break;
            case GesModelKind.Map:
                text.Append(":Map");
                break;
            case GesModelKind.Handle:
                text.Append('@').Append(value.Handle);
                if (value.Versioned) text.Append('~');
                break;
            case GesModelKind.HandleMap:
                text.Append(":Map(@").Append(value.Handle).Append(" → ");
                Describe(value.Element!.Value, text);
                text.Append(')');
                if (value.Max is { } handleMapMax) text.Append(" max ").Append(handleMapMax);
                break;
            case GesModelKind.Dice:
                text.Append(":Dice");
                if (value.Max is { } diceMax) text.Append(" max ").Append(diceMax);
                if (value.Lower is not null) text.Append(" between ").Append(Decimal(value.Lower)).Append(" and ").Append(Decimal(value.Upper!));
                break;
            case GesModelKind.Point or GesModelKind.Vector or GesModelKind.Box or GesModelKind.Poly or GesModelKind.Disc:
                text.Append(':').Append(value.Kind.ToString());
                if (value.Unit != "none") text.Append('(').Append(value.Unit).Append(')');
                if (value.Kind == GesModelKind.Poly && value.Max is { } polyMax) text.Append(" max ").Append(polyMax);
                if (value.Axes.Count > 0) text.Append(" { ").Append(string.Join(", ", value.Axes)).Append(" }");
                break;
            case GesModelKind.Schema:
                text.Append(':').Append(value.Schema);
                break;
            case GesModelKind.Temporal:
                text.Append(':').Append(value.Temporal);
                if (value.Temporal == GesSchemaTypeKind.Duration && value.DurationForm != GesSchemaDurationForm.Full)
                    text.Append(' ').Append(GesSchemaLayoutJson.DurationFormName(value.DurationForm));
                if (value.TemporalLower is { } lower && value.TemporalUpper is { } upper)
                    text.Append(" between '").Append(GesSchemaTemporal.Write(value.Temporal, lower)).Append("' and '").Append(GesSchemaTemporal.Write(value.Temporal, upper)).Append('\'');
                break;
            case GesModelKind.Failure:
                text.Append(":Failure");
                if (value.Alternatives[0].Value.Tags is { Count: > 0 } reasons) text.Append("(#").Append(string.Join(", #", reasons)).Append(')');
                if (value.Alternatives.Count > 1) text.Append(" with :").Append(value.Alternatives[1].Value.Schema);
                break;
            case GesModelKind.Union:
                for (var index = 0; index < value.Alternatives.Count; index++)
                {
                    if (index > 0) text.Append(" | ");
                    Describe(value.Alternatives[index].Value, text);
                }

                break;
            default:
                text.Append(":Nothing");
                break;
        }
    }

    // A canonical decimal `<significand>e<exponent>` as plain digits; a parameter name stays as it is.
    // A Percentage's limits are fractions, written with a shift of two and a percent sign.
    internal static string Decimal(string canonical, int shift = 0)
    {
        // Only a canonical decimal starts with a digit or a minus sign; a parameter's name, such as worldHeight, may hold an e.
        var e = canonical.Length > 0 && (canonical[0] == '-' || canonical[0] is >= '0' and <= '9') ? canonical.IndexOf('e') : -1;
        if (e < 0) return canonical;
        var digits = canonical.Substring(0, e);
        var exponent = int.Parse(canonical.Substring(e + 1), System.Globalization.CultureInfo.InvariantCulture) + shift;
        var percent = shift == 2 ? "%" : "";
        var negative = digits.StartsWith("-", System.StringComparison.Ordinal);
        if (negative) digits = digits.Substring(1);
        if (exponent >= 0) digits = digits == "0" ? "0" : digits + new string('0', exponent);
        else
        {
            var point = digits.Length + exponent;
            digits = point > 0 ? digits.Substring(0, point) + "." + digits.Substring(point) : "0." + new string('0', -point) + digits;
        }

        return (negative ? "-" + digits : digits) + percent;
    }

    // The header of a model file: the roots and their schema hashes, without parameters, which models never use.
    internal static string Header(GesModelLayout layout)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated>\n");
        text.Append("//     Generated by `ges schema generate` as models of ").Append(layout.Roots.Count == 1 ? "the root " : "the roots ").Append(string.Join(", ", layout.Roots)).Append(".\n");
        text.Append("//     Do not edit it; generate it again when a schema changes.\n");
        foreach (var root in layout.Roots)
            text.Append("//     ").Append(root).Append(": schema hash ").Append(GesSchemaLayoutJson.Hex(layout.Type(root).Hash)).Append(".\n");
        // The declarations that the models of other namespaces give this generation, by their declared names, one line per
        // used generation.
        for (var group = 0; group < (layout.UsedModels?.Count ?? 0); group++)
        {
            var used = layout.UsedModels![group];
            var shared = new SortedSet<string>(GesText.ScalarComparer);
            foreach (var type in layout.Types)
                if (type.Shared && type.Group == group) shared.Add(":" + type.Declared);
            foreach (var protocol in layout.Protocols)
                if (protocol.Shared && protocol.Group == group) shared.Add(":" + protocol.Name);
            foreach (var name in layout.SharedTagSets)
                if (layout.TagSetGroups[name] == group) shared.Add(":" + name);
            foreach (var name in layout.SharedUnions)
                if (layout.UnionGroups[name] == group) shared.Add(":" + name);
            foreach (var handle in layout.Handles)
                if (handle.Shared && handle.Group == group) shared.Add("@" + handle.Name);
            text.Append(used.Length == 0 ? "//     Uses the top-level models for " : "//     Uses the models in '" + used + "' for ").Append(shared.Count == 0 ? "none of its parts" : string.Join(", ", shared)).Append(".\n");
        }

        text.Append("// </auto-generated>\n");
        return text.ToString();
    }
}
