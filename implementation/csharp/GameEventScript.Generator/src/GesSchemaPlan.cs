// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// What every emitter generates, independent of the language: per type its members in wire order with their node offsets,
// the field paths in node order for errors, and the nested types it declares. Names are bases in PascalCase that each
// emitter spells for its language. A type that holds a Text or List, directly or through a nested type, is a class, whose
// storage grows on demand; other types are structs.
internal sealed class GesPlanType
{
    internal GesLayoutType Layout = new();
    internal string Name = "";
    internal GesSchemaKind Kind;
    internal bool IsClass;

    // A synthesized type that shares the paths of its owner: a list's element, or a failure with details.
    internal bool IsItem;
    internal bool IsFailure;

    // The depth of a recursive schema's List of itself, 0 for other types. Only such a schema takes the level of its record
    // in the recursion, since its deepest List holds nothing; every other type keeps constant offsets.
    internal int Depth;
    internal List<string> Paths = [];
    internal List<GesPlanField> Fields = [];

    // A message's tags, each a Boolean member at its node.
    internal List<(string Tag, string Base, int Node)> Tags = [];

    // A message set's members as generated type names, and their declared names, which name the cases.
    internal List<string> Members = [];
    internal List<string> MemberNames = [];

    // Each member of a message set: its declared name, which names its case, and its generated type.
    internal IEnumerable<(string Member, string Record)> MemberPairs
    {
        get
        {
            for (var index = 0; index < Members.Count; index++) yield return (MemberNames[index], Members[index]);
        }
    }
    internal bool MembersAreClasses;
}

// A packed schema's word as wire code reads it: its type, its bits and each field of a fixed width below it, with the node
// whose path an error names, its first bit and the largest valid index when its bits allow more.
internal sealed class GesPackedWord
{
    internal string Type = "";
    internal int Bits;
    internal int Width;
    internal List<(int Node, int Shift, int Width, ulong? Largest)> Leaves = [];

    // Whether every word of its bits is valid, so that a read needs no check.
    internal bool Full => Leaves.TrueForAll(leaf => leaf.Largest is null);

    internal static GesPackedWord Of(GesSchemaLayout layout, string name, int node)
    {
        var type = layout.Type(name);
        var word = new GesPackedWord { Type = name, Bits = type.PackedBits, Width = type.PackedWidth };
        var shift = 0;
        Add(layout, type, node + 1, ref shift, word.Leaves);
        return word;
    }

    // The leaves of a packed type's fields from `node` on; a nested packed schema has a group node before its own.
    private static int Add(GesSchemaLayout layout, GesLayoutType type, int node, ref int shift, List<(int, int, int, ulong?)> leaves)
    {
        foreach (var field in type.Fields)
        {
            if (field.Encoding.Kind == GesLayoutKind.Schema)
            {
                node = Add(layout, layout.Type(field.Encoding.Schema), node + 1, ref shift, leaves);
                continue;
            }

            leaves.Add((node, shift, field.Encoding.Bits, GesPackedLargest(field.Encoding)));
            shift += field.Encoding.Bits;
            node++;
        }

        return node;
    }

    // The largest valid index of a field, null when every index of its bits is valid.
    private static ulong? GesPackedLargest(GesLayoutEncoding encoding)
    {
        var full = encoding.Width >= 64 ? ulong.MaxValue : (1UL << encoding.Width) - 1;
        var largest = encoding.Kind switch
        {
            GesLayoutKind.Tag => (ulong)encoding.Tags.Count - 1,
            GesLayoutKind.Integer or GesLayoutKind.Quantized => encoding.MaxIndex,
            _ => full
        };
        return largest < full ? largest : null;
    }
}

internal sealed class GesPlanField
{
    internal GesLayoutField Layout = new();
    internal string Base = "";
    internal bool Optional;
    internal bool Key;
    internal GesPlanValue Value = new();
}

// One encoding at a node, stored in the member named by Base. A union holds its alternatives, a Point or Vector its axes,
// and a List its element: a value of the element encoding, or a synthesized item type for a union, Text or List.
internal sealed class GesPlanValue
{
    internal string Base = "";
    internal string Label = "";
    internal int Node;
    internal GesLayoutEncoding Encoding = new();
    internal List<GesPlanValue> Axes = [];

    // The corners of a Box, as the Points that its Min and Max hold, or the centre and the radius of a Disc.
    internal List<GesPlanValue> Corners = [];
    internal List<GesPlanValue> Alternatives = [];
    internal GesPlanValue? Element;
    internal GesPlanType? Item;

    // Whether the value refers to a type that is a class.
    internal bool IsClass;

    // The word of a packed schema that the value refers to, null for every other value.
    internal GesPackedWord? Packed;

    // Whether the value is the element of a recursive List: its schema's record one level deeper, whose nodes follow the
    // declaring schema's own nodes. In a union element it is the alternative of that schema.
    internal bool Recursive;

    // Whether the value is the item element of a recursive List of a union, whose item takes the level of the record that
    // holds the List.
    internal bool PassesLevel;

    // The depth of a recursive List of the schema that holds it, 0 for every other value. Where `with` copies such a List
    // into another schema, it is an ordinary List there.
    internal int Depth;

    // How an emitter spells the type of a Tag of a named tag set, which is declared once beside the records.
    internal string TagType = "";

    // A handle: its type and, for a type with a part, its root's type; an emitter spells the type `<Name>Handle` with HandleType.
    internal GesLayoutHandle? Handle;
    internal GesLayoutHandle? HandleRoot;
    internal string HandleType = "";

    // Whether the value is a Map with handle keys, planned as a List of entries with a Key and a Value in key order.
    internal bool HandleMap;
}

internal static class GesSchemaPlanner
{
    // The named tag sets the types use, in order of first use, with their members; each Tag of a set gets the type that an
    // emitter spells with the qualifier in front of the set's name.
    internal static List<(string Name, List<string> Tags)> TagSets(List<GesPlanType> types, string qualifier)
    {
        var sets = new List<(string Name, List<string> Tags)>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        var visited = new HashSet<GesPlanType>();
        foreach (var type in types) TagSets(type, qualifier, sets, seen, visited);
        return sets;
    }

    private static void TagSets(GesPlanType type, string qualifier, List<(string Name, List<string> Tags)> sets, HashSet<string> seen, HashSet<GesPlanType> visited)
    {
        if (!visited.Add(type)) return;
        foreach (var field in type.Fields) TagSets(field.Value, qualifier, sets, seen, visited);
    }

    private static void TagSets(GesPlanValue value, string qualifier, List<(string Name, List<string> Tags)> sets, HashSet<string> seen, HashSet<GesPlanType> visited)
    {
        if (value.Encoding.Kind == GesLayoutKind.Tag && value.Encoding.TagSet.Length > 0)
        {
            value.TagType = qualifier + value.Encoding.TagSet;
            if (seen.Add(value.Encoding.TagSet)) sets.Add((value.Encoding.TagSet, value.Encoding.Tags));
        }

        foreach (var alternative in value.Alternatives) TagSets(alternative, qualifier, sets, seen, visited);
        if (value.Element is not null) TagSets(value.Element, qualifier, sets, seen, visited);
        if (value.Item is not null) TagSets(value.Item, qualifier, sets, seen, visited);
    }

    // The schemas that are elements of a keyed list, which compare and read their keys for the list's delta.
    internal static HashSet<string> KeyedElements(List<GesPlanType> types)
    {
        var elements = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in types)
            foreach (var field in type.Fields) KeyedElements(field.Value, elements);
        return elements;
    }

    private static void KeyedElements(GesPlanValue value, HashSet<string> elements)
    {
        if (value.Encoding.Kind == GesLayoutKind.List && value.Encoding.Keyed) elements.Add(value.Element!.Encoding.Schema);
        foreach (var alternative in value.Alternatives) KeyedElements(alternative, elements);
        if (value.Item is not null)
            foreach (var field in value.Item.Fields) KeyedElements(field.Value, elements);
        else if (value.Element is not null) KeyedElements(value.Element, elements);
    }

    // Whether a value holds storage that a read writes into besides the record's own fields: a class schema, a list of classes
    // with its pool or, when lists count as storage, any list.
    internal static bool HoldsStorage(GesPlanValue value, bool lists) => value.Encoding.Kind switch
    {
        GesLayoutKind.Schema => value.IsClass,
        GesLayoutKind.List => lists || value.Element!.IsClass,
        GesLayoutKind.Union => value.Alternatives.Exists(alternative => HoldsStorage(alternative, lists)),
        _ => false,
    };

    // The axes of a Point or Vector that its block leaves out: they are not transmitted, are written only when zero and read as zero.
    internal static List<string> Omitted(GesPlanValue value)
    {
        var omitted = new List<string> { "X", "Y", "Z" };
        foreach (var axis in value.Axes) omitted.Remove(axis.Base);
        return omitted;
    }

    internal static bool Keyed(GesPlanValue value) => value.Encoding.Kind == GesLayoutKind.List && value.Encoding.Keyed;

    // Whether a record's key is a Text or a Tag without a set, which compares by its UTF-8 bytes instead of an order number.
    internal static bool TextKey(GesPlanType type) => type.Fields.Count > 0 && type.Fields[0].Key && type.Fields[0].Value.Encoding.Kind == GesLayoutKind.Text;

    internal static bool HasKeyed(GesPlanValue value) => Keyed(value) || value.Alternatives.Exists(HasKeyed);

    // The translator of wire records' computed fields: an optional field on a path is read only where its presence flag is
    // set, and a computed field through its property or exact value.
    internal static GesComputedEmitter Computed(List<GesPlanType> types, string helper, bool swift) => new(swift, helper, new WireAccess(types, swift, null));

    // TypeScript wire records hold an absent optional field as undefined: a path tests it and then asserts it, and members
    // always start at `this`. An integer is a bigint where `big` says so.
    internal static GesComputedEmitter ComputedTypeScript(List<GesPlanType> types, string helper, Func<GesPlanValue, bool> big)
        => new(false, helper, new WireAccess(types, true, big), typescript: true);

    private sealed class WireAccess(List<GesPlanType> types, bool swift, Func<GesPlanValue, bool>? big) : IGesComputedAccess
    {
        public GesComputedReach Reach(string root, string owner, string[] path)
        {
            var reach = new GesComputedReach { Text = big is not null && root.Length == 0 ? "this" : root };
            var type = Type(owner);
            GesPlanValue? value = null;
            for (var step = 0; step < path.Length; step++)
            {
                var name = path[step];
                var field = type!.Fields.Find(candidate => candidate.Layout.Name == name);
                if (field is null)
                {
                    reach.ComputedOwner = type.Name;
                    reach.ComputedName = name;
                    return reach;
                }

                if (big is not null)
                {
                    var member = Join(reach.Text, Member(field.Base));
                    if (field.Optional) reach.Conditions.Add((step, member + " !== undefined"));
                    reach.Text = field.Optional ? member + "!" : member;
                }
                else
                {
                    if (field.Optional) reach.Conditions.Add((step, Join(reach.Text, (swift ? "has" : "Has") + field.Base)));
                    reach.Text = Join(reach.Text, Member(field.Base));
                }

                value = field.Value;
                type = value.Encoding.Kind == GesLayoutKind.Schema ? Type(value.Encoding.Schema) : null;
            }

            if (value is not null) Declare(value, reach);
            return reach;
        }

        public GesComputedReach Element(string root, string owner, string[] path)
        {
            var list = Value(owner, path);
            // An element that is a list itself is the single field of a generated item.
            var reach = new GesComputedReach { Text = list.Item is { } item ? Join(root, Member(item.Fields[0].Base)) : root };
            Declare(ElementValue(list), reach);
            return reach;
        }

        private static GesPlanValue ElementValue(GesPlanValue list) => list.Item is { } item ? item.Fields[0].Value : list.Element!;

        public string ElementOwner(string owner, string[] path)
        {
            var element = Value(owner, path).Element!;
            return element.Encoding.Kind == GesLayoutKind.Schema ? element.Encoding.Schema : "";
        }

        public GesResolvedComputed[] Computed(string owner) => Type(owner)!.Layout.Computed;

        public bool NarrowIntegers => false;

        // TypeScript wire records hold a closed Tag as its name; C# and Swift in an enum of its index.
        public bool TagNames => big is not null;

        // The declared range of a number and the largest count of a list.
        private void Declare(GesPlanValue value, GesComputedReach reach)
        {
            var encoding = value.Encoding;
            switch (encoding.Kind)
            {
                case GesLayoutKind.Integer:
                    reach.Integer = true;
                    reach.Big = big is not null && big(value);
                    reach.Lower = encoding.Range ? encoding.Lower : long.MinValue;
                    reach.Upper = encoding.Range ? encoding.Lower + (double)encoding.MaxIndex : long.MaxValue;
                    break;
                case GesLayoutKind.Quantized:
                    reach.Lower = encoding.LowerValue;
                    reach.Upper = encoding.UpperValue;
                    break;
                case GesLayoutKind.Float when encoding.Range:
                    reach.Lower = encoding.LowerValue;
                    reach.Upper = encoding.UpperValue;
                    break;
                case GesLayoutKind.List:
                    reach.MaxCount = encoding.MaxCount;
                    break;
            }
        }

        private GesPlanValue Value(string owner, string[] path)
        {
            var type = Type(owner);
            GesPlanValue? value = null;
            foreach (var name in path)
            {
                value = name.Length == 0 ? ElementValue(value!) : type!.Fields.Find(candidate => candidate.Layout.Name == name)!.Value;
                type = value.Encoding.Kind == GesLayoutKind.Schema ? Type(value.Encoding.Schema) : null;
            }

            return value!;
        }

        private GesPlanType? Type(string name) => name.Length == 0 ? null : types.Find(type => type.Name == name);

        private static string Join(string root, string member) => root.Length == 0 ? member : root + "." + member;

        private string Member(string pascal)
        {
            if (!swift) return pascal;
            var camel = Camel(pascal);
            return big is null && GesSwiftEmitter.Keywords.Contains(camel) ? "`" + camel + "`" : camel;
        }
    }

    internal static List<GesPlanType> Plan(GesSchemaLayout layout)
    {
        var context = new Context(layout);
        var result = new List<GesPlanType>();
        foreach (var type in layout.Types) result.Add(Type(context, type));
        return result;
    }

    private sealed class Context(GesSchemaLayout layout)
    {
        internal GesSchemaLayout Layout { get; } = layout;

        internal Dictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, List<string>> Paths { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, bool> Classes { get; } = new(StringComparer.Ordinal);
    }

    private static GesPlanType Type(Context context, GesLayoutType type)
    {
        var plan = new GesPlanType { Layout = type, Name = type.Name, Kind = type.Kind, IsClass = IsClass(context, type.Name) };
        if (type.Kind == GesSchemaKind.Messages)
        {
            plan.Members.AddRange(type.Members);
            plan.MemberNames.AddRange(type.MemberNames);
            foreach (var member in type.Members) plan.MembersAreClasses |= IsClass(context, member);
            plan.MembersAreClasses |= type.Fields.Exists(field => HoldsStorage(context, field.Encoding));
            if (type.Fields.Count == 0) return plan;
        }

        plan.Paths = Paths(context, type);
        var node = 0;
        foreach (var field in type.Fields)
        {
            var planned = new GesPlanField { Layout = field, Base = Member(field.Name, type.Name), Optional = field.Optional, Key = field.Key };
            planned.Value = Value(context, field.Encoding, planned.Base, "", node);
            node += Count(context.Layout, field.Encoding, context.Counts, type.Name);
            plan.Fields.Add(planned);
        }

        // A message set's parameters are its own fields; its members keep their own types.
        if (type.Kind == GesSchemaKind.Messages) return plan;

        foreach (var tag in type.Tags) plan.Tags.Add((tag, Member(tag, type.Name), node++));

        // The element of a recursive List and its nodes come after the schema's own nodes, so that every own node keeps its
        // offset at every level and only the element's subtree, whose size depends on the level, varies.
        foreach (var field in plan.Fields)
        {
            if (!Recursive(field.Layout.Encoding, type.Name)) continue;
            plan.Depth = field.Value.Depth = field.Value.Encoding.Depth;
            field.Value.Element!.Node = node;
            if (field.Value.Item is not { } item)
            {
                field.Value.Element.Recursive = true;
                continue;
            }

            // A union of scalars and the schema itself: the item takes the level of the record that holds the List, and the
            // schema's nodes come after the union's own ones, so that every other alternative keeps its offset at every level.
            item.Depth = plan.Depth;
            field.Value.Element.PassesLevel = true;
            SelfLast(context, item.Fields[0].Value, type.Name);
        }

        return plan;
    }

    private static GesPlanValue Value(Context context, GesLayoutEncoding encoding, string name, string label, int node)
    {
        var value = new GesPlanValue { Base = name, Label = label, Node = node, Encoding = encoding, IsClass = HoldsStorage(context, encoding) };
        if (encoding.Kind == GesLayoutKind.Schema && context.Layout.Type(encoding.Schema).PackedWidth > 0) value.Packed = GesPackedWord.Of(context.Layout, encoding.Schema, node);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                var axisNode = node + 1;
                foreach (var axis in encoding.Axes)
                {
                    value.Axes.Add(new GesPlanValue { Base = Pascal(axis.Name), Label = axis.Name, Node = axisNode, Encoding = axis.Encoding });
                    axisNode++;
                }

                break;
            case GesLayoutKind.Box:
                var cornerNode = node + 1;
                foreach (var corner in encoding.Corners)
                {
                    value.Corners.Add(Value(context, corner.Encoding, corner.Name == "lower" ? "Min" : "Max", corner.Name, cornerNode));
                    cornerNode += 1 + corner.Encoding.Axes.Count;
                }

                break;
            case GesLayoutKind.Temporal when encoding.TemporalKind == GesSchemaTypeKind.Duration:
                // The parts of a Duration, which are its members of the same names.
                var durationNode = node + 1;
                foreach (var part in encoding.Corners) value.Corners.Add(Value(context, part.Encoding, Pascal(part.Name), part.Name, durationNode++));
                break;
            case GesLayoutKind.Disc:
                var partNode = node + 1;
                foreach (var part in encoding.Corners)
                {
                    value.Corners.Add(Value(context, part.Encoding, Pascal(part.Name), part.Name, partNode));
                    partNode += 1 + part.Encoding.Axes.Count;
                }

                break;
            case GesLayoutKind.Union:
                var alternativeNode = node + 1;
                foreach (var alternative in encoding.Alternatives)
                {
                    value.Alternatives.Add(Value(context, alternative.Encoding, name + Pascal(alternative.Name), Pascal(alternative.Name), alternativeNode));
                    alternativeNode += Count(context.Layout, alternative.Encoding, context.Counts);
                }

                break;
            case GesLayoutKind.Handle:
                value.Handle = context.Layout.Handle(encoding.Handle);
                value.HandleType = value.Handle.Name + "Handle";
                if (value.Handle.HasPart) value.HandleRoot = context.Layout.Handle(value.Handle.Root);
                break;
            case GesLayoutKind.HandleMap:
                // The List node, each entry's group, the key and its nodes, then the value; an entry's fields count from its group.
                var list = new GesLayoutEncoding { Kind = GesLayoutKind.List, MaxCount = encoding.MaxCount, Width = encoding.Width, Element = encoding.Element };
                var key = new GesLayoutEncoding { Kind = GesLayoutKind.Handle, Handle = encoding.Handle };
                var keyNodes = Count(context.Layout, key, context.Counts);
                var entry = new GesPlanType { Name = name + "Entry", Kind = GesSchemaKind.Schema, IsItem = true, IsClass = HoldsStorage(context, encoding.Element!.Encoding) };
                var keyPath = encoding.Element.Path.Substring(0, encoding.Element.Path.Length - ".value".Length) + ".key";
                entry.Fields.Add(new GesPlanField { Layout = new GesLayoutField { Name = "key", Path = keyPath, Encoding = key }, Base = "Key", Value = Value(context, key, "Key", "", 1) });
                entry.Fields.Add(new GesPlanField { Layout = encoding.Element, Base = "Value", Value = Value(context, encoding.Element.Encoding, "Value", "", 1 + keyNodes) });
                value.Encoding = list;
                value.HandleMap = true;
                value.IsClass = true;
                value.Item = entry;
                value.Element = new GesPlanValue { Base = name + "Entry", Node = node + 1, Encoding = new GesLayoutEncoding { Kind = GesLayoutKind.Schema, Schema = name + "Entry" }, IsClass = entry.IsClass };
                break;
            case GesLayoutKind.Failure when encoding.Corners.Count == 0:
                // A failure without details is its tag.
                value.Encoding = new GesLayoutEncoding { Kind = GesLayoutKind.Tag, Tags = encoding.Tags, Width = encoding.Width };
                break;
            case GesLayoutKind.Failure:
                // A failure with details is a record of its tag and its details, whose nodes follow the failure's group.
                var reason = new GesPlanType { Name = name + "Reason", Kind = GesSchemaKind.Schema, IsItem = true, IsFailure = true, IsClass = value.IsClass };
                reason.Fields.Add(new GesPlanField { Layout = encoding.Corners[0], Base = "Tag", Value = Value(context, encoding.Corners[0].Encoding, "Tag", "", 0) });
                reason.Fields.Add(new GesPlanField { Layout = encoding.Corners[1], Base = "Details", Optional = true, Value = Value(context, encoding.Corners[1].Encoding, "Details", "", 1) });
                value.Encoding = new GesLayoutEncoding { Kind = GesLayoutKind.Schema, Schema = reason.Name };
                value.Item = reason;
                break;
            case GesLayoutKind.List:
                var element = encoding.Element!.Encoding;
                if (element.Kind is GesLayoutKind.Union or GesLayoutKind.Text or GesLayoutKind.Bytes or GesLayoutKind.List)
                {
                    // The item's single field sits at node 0 of the paths its owner passes on.
                    var item = new GesPlanType { Name = name + "Item", Kind = GesSchemaKind.Schema, IsItem = true, IsClass = HoldsStorage(context, element) };
                    item.Fields.Add(new GesPlanField { Layout = encoding.Element, Base = "Value", Value = Value(context, element, "Value", "", 0) });
                    value.Item = item;
                    value.Element = new GesPlanValue { Base = name + "Item", Node = node + 1, Encoding = element, IsClass = item.IsClass };
                }
                else value.Element = Value(context, element, name + "Item", "", node + 1);

                break;
        }

        return value;
    }

    // Whether values of an encoding need storage that grows, so that their type is a class.
    private static bool HoldsStorage(Context context, GesLayoutEncoding encoding) => encoding.Kind switch
    {
        GesLayoutKind.Text or GesLayoutKind.Bytes or GesLayoutKind.List or GesLayoutKind.HandleMap => true,
        GesLayoutKind.Schema => IsClass(context, encoding.Schema),
        GesLayoutKind.Failure => encoding.Corners.Exists(part => HoldsStorage(context, part.Encoding)),
        GesLayoutKind.Union => encoding.Alternatives.Exists(alternative => HoldsStorage(context, alternative.Encoding)),
        _ => false
    };

    private static bool IsClass(Context context, string name)
    {
        if (context.Classes.TryGetValue(name, out var known)) return known;
        var type = context.Layout.Type(name);
        var result = type.Kind == GesSchemaKind.Messages
            ? type.Members.Exists(member => IsClass(context, member)) || type.Fields.Exists(field => HoldsStorage(context, field.Encoding))
            : type.Fields.Exists(field => HoldsStorage(context, field.Encoding));
        context.Classes[name] = result;
        return result;
    }

    // Plans the alternatives of a recursive union again, with the schema's alternative after the others.
    private static void SelfLast(Context context, GesPlanValue union, string owner)
    {
        var alternatives = union.Encoding.Alternatives;
        var node = union.Node + 1;
        var self = 0;
        for (var index = 0; index < alternatives.Count; index++)
        {
            if (alternatives[index].Encoding.Schema == owner)
            {
                self = index;
                continue;
            }

            union.Alternatives[index] = Value(context, alternatives[index].Encoding, union.Base + Pascal(alternatives[index].Name), Pascal(alternatives[index].Name), node);
            node += Count(context.Layout, alternatives[index].Encoding, context.Counts);
        }

        union.Alternatives[self].Node = node;
        union.Alternatives[self].Recursive = true;
    }

    // Whether an encoding is a recursive List of the schema that holds it, alone or as an alternative of its element.
    private static bool Recursive(GesLayoutEncoding encoding, string owner)
        => encoding.Kind == GesLayoutKind.List && encoding.Depth > 0 && SelfAlternative(encoding.Element!) is not null && SelfAlternative(encoding.Element!)!.Encoding.Schema == owner;

    // The element of a recursive List that is its schema: the element itself or the schema alternative of its union.
    private static GesLayoutField? SelfAlternative(GesLayoutField element)
        => element.Encoding.Kind == GesLayoutKind.Union ? element.Encoding.Alternatives.Find(alternative => alternative.Encoding.Kind == GesLayoutKind.Schema) : element;

    // The nodes of a recursive List's element at one level, without the schema's own: one for a schema, and for a union the
    // union, its other alternatives and the schema's group.
    private static int ElementNodes(GesSchemaLayout layout, GesLayoutEncoding list, string owner, Dictionary<string, int> counts)
    {
        var element = list.Element!.Encoding;
        if (element.Kind != GesLayoutKind.Union) return 1;
        var total = 2;
        foreach (var alternative in element.Alternatives)
            if (alternative.Encoding.Schema != owner) total += Count(layout, alternative.Encoding, counts);
        return total;
    }

    // The number of nodes an encoding occupies in a bound layout; the element of a recursive List of `owner` is counted
    // apart, after its own nodes.
    internal static int Count(GesSchemaLayout layout, GesLayoutEncoding encoding, Dictionary<string, int> counts, string owner = "")
    {
        switch (encoding.Kind)
        {
            case GesLayoutKind.List:
                return Recursive(encoding, owner) ? 1 : 1 + Count(layout, encoding.Element!.Encoding, counts);
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                return 1 + encoding.Axes.Count;
            case GesLayoutKind.Box:
                return 1 + 2 * (1 + encoding.Corners[0].Encoding.Axes.Count);
            case GesLayoutKind.Disc:
                return encoding.Corners.Count + 1 + encoding.Corners[0].Encoding.Axes.Count;
            case GesLayoutKind.Temporal:
                return 1 + encoding.Corners.Count;
            case GesLayoutKind.Failure:
                return encoding.Corners.Count == 0 ? 1 : 2 + Count(layout, encoding.Corners[1].Encoding, counts);
            case GesLayoutKind.Handle:
                var handle = layout.Handle(encoding.Handle);
                return 2 + (encoding.Versioned ? 1 : 0) + (handle.HasPart ? 1 : 0);
            case GesLayoutKind.HandleMap:
                return 2 + Count(layout, new GesLayoutEncoding { Kind = GesLayoutKind.Handle, Handle = encoding.Handle }, counts) + Count(layout, encoding.Element!.Encoding, counts);
            case GesLayoutKind.Union:
                var total = 1;
                foreach (var alternative in encoding.Alternatives) total += Count(layout, alternative.Encoding, counts);
                return total;
            case GesLayoutKind.Schema:
                if (!counts.TryGetValue(encoding.Schema, out var nested))
                {
                    nested = Nodes(layout, layout.Type(encoding.Schema), 1, counts);
                    counts[encoding.Schema] = nested;
                }

                return 1 + nested;
            default:
                return 1;
        }
    }

    // The nodes of a schema's fields at a level of its recursion: its own nodes and, below the depth of a recursive List, the
    // element and its nodes one level deeper.
    private static int Nodes(GesSchemaLayout layout, GesLayoutType type, int level, Dictionary<string, int> counts)
    {
        var total = 0;
        GesLayoutEncoding? recursive = null;
        foreach (var field in type.Fields)
        {
            total += Count(layout, field.Encoding, counts, type.Name);
            if (Recursive(field.Encoding, type.Name)) recursive = field.Encoding;
        }

        return recursive is not null && level < recursive.Depth ? total + ElementNodes(layout, recursive, type.Name, counts) + Nodes(layout, type, level + 1, counts) : total;
    }

    // The paths of a type's nodes in order; a nested schema's paths follow its field's path, and a message's tags its fields.
    // A recursive List's element and its paths come last, one level deeper each time.
    private static List<string> Paths(Context context, GesLayoutType type) => Paths(context.Layout, type, context.Paths);

    private static List<string> Paths(GesSchemaLayout layout, GesLayoutType type, Dictionary<string, List<string>> cache)
    {
        if (cache.TryGetValue(type.Name, out var known)) return known;
        var paths = Paths(layout, type, 1, cache);
        cache[type.Name] = paths;
        return paths;
    }

    private static List<string> Paths(GesSchemaLayout layout, GesLayoutType type, int level, Dictionary<string, List<string>> cache)
    {
        var paths = new List<string>();
        foreach (var field in type.Fields) Paths(layout, field.Path, field.Encoding, paths, cache, type.Name);
        foreach (var tag in type.Tags) paths.Add("#" + tag);
        foreach (var field in type.Fields)
        {
            if (!Recursive(field.Encoding, type.Name) || level >= field.Encoding.Depth) continue;
            var element = field.Encoding.Element!;
            paths.Add(element.Path);
            var self = element;
            if (element.Encoding.Kind == GesLayoutKind.Union)
            {
                // The schema's alternative and its nodes come after the other alternatives.
                foreach (var alternative in element.Encoding.Alternatives)
                    if (alternative.Encoding.Schema != type.Name) Paths(layout, alternative.Path, alternative.Encoding, paths, cache);
                self = SelfAlternative(element)!;
                paths.Add(self.Path);
            }

            foreach (var nested in Paths(layout, type, level + 1, cache)) paths.Add(self.Path + "." + nested);
        }

        return paths;
    }

    private static void Paths(GesSchemaLayout layout, string path, GesLayoutEncoding encoding, List<string> paths, Dictionary<string, List<string>> cache, string owner = "")
    {
        paths.Add(path);
        switch (encoding.Kind)
        {
            case GesLayoutKind.List:
                if (!Recursive(encoding, owner)) Paths(layout, encoding.Element!.Path, encoding.Element.Encoding, paths, cache);
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                foreach (var axis in encoding.Axes) paths.Add(axis.Path);
                break;
            case GesLayoutKind.Box or GesLayoutKind.Disc or GesLayoutKind.Temporal or GesLayoutKind.Failure:
                foreach (var corner in encoding.Corners) Paths(layout, corner.Path, corner.Encoding, paths, cache);
                break;
            case GesLayoutKind.Union:
                foreach (var alternative in encoding.Alternatives) Paths(layout, alternative.Path, alternative.Encoding, paths, cache);
                break;
            case GesLayoutKind.Schema:
                foreach (var nested in Paths(layout, layout.Type(encoding.Schema), cache)) paths.Add(path + "." + nested);
                break;
            case GesLayoutKind.Handle:
                paths.Add(path + ".id");
                if (encoding.Versioned) paths.Add(path + ".version");
                if (layout.Handle(encoding.Handle).HasPart) paths.Add(path + ".part");
                break;
            case GesLayoutKind.HandleMap:
                paths.Add(encoding.Element!.Path.Substring(0, encoding.Element.Path.Length - ".value".Length));
                Paths(layout, encoding.Element.Path.Substring(0, encoding.Element.Path.Length - ".value".Length) + ".key", new GesLayoutEncoding { Kind = GesLayoutKind.Handle, Handle = encoding.Handle }, paths, cache);
                Paths(layout, encoding.Element.Path, encoding.Element.Encoding, paths, cache);
                break;
        }
    }

    // A member that would carry its type's name gets a suffix, since C# forbids such a member.
    private static string Member(string name, string type) => Pascal(name) == type ? Pascal(name) + "Value" : Pascal(name);

    internal static string Pascal(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);

    // The internal name a declared one gives: the storage, pool or method of a field or computed field. `_` ends the declared
    // name, which no field name holds, and the internal members that the generators themselves give a record hold none after the leading
    // two (`__same`, `__Busy`). So a derived name never equals an internal one, whatever the declared name is, and the roles of
    // two declared names never meet either (`__Name_Length` of name beside `__NameLength_` of nameLength).
    internal static string Private(string name, string role = "") => "__" + name + "_" + role;

    internal static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

    // Qualifies the packed types that values refer to, everywhere below them.
    // Qualifies the handle types of a value with the namespace that declares them.
    internal static void QualifyHandles(GesPlanValue value, string qualifier)
    {
        if (value.Handle is not null && value.HandleType.IndexOf('.') < 0) value.HandleType = qualifier + value.HandleType;
        if (value.Element is not null) QualifyHandles(value.Element, qualifier);
        if (value.Item is not null)
            foreach (var field in value.Item.Fields) QualifyHandles(field.Value, qualifier);
        foreach (var alternative in value.Alternatives) QualifyHandles(alternative, qualifier);
    }

    internal static void QualifyPacked(GesPlanValue value, string qualifier)
    {
        if (value.Packed is { } word && word.Type.IndexOf('.') < 0) word.Type = qualifier + word.Type;
        if (value.Element is not null) QualifyPacked(value.Element, qualifier);
        if (value.Item is not null)
            foreach (var field in value.Item.Fields) QualifyPacked(field.Value, qualifier);
        foreach (var alternative in value.Alternatives) QualifyPacked(alternative, qualifier);
    }

    // Checks a namespace of dot-separated identifiers that are no keywords of the language.
    internal static List<string> Namespace(string text, ISet<string> keywords)
    {
        var parts = new List<string>();
        if (text.Length == 0) return parts;
        foreach (var part in text.Split('.'))
        {
            var valid = part.Length > 0 && (IsLetter(part[0]) || part[0] == '_') && !keywords.Contains(part);
            foreach (var character in part) valid &= IsLetter(character) || character == '_' || character is >= '0' and <= '9';
            if (!valid) throw new GesGeneratorException(GesGeneratorException.InvalidNamespace, $"The namespace '{text}' is no sequence of identifiers.");
            parts.Add(part);
        }

        return parts;
    }

    private static bool IsLetter(char character) => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    // Fails when two generated members of one scope get the same name.
    // A record's nested types are named after its fields. Each would hide a top-level type or tag set of the same name for
    // every reference inside the record, so that name fails like any other collision; their origins carry this prefix.
    internal const string NestedTypeOrigin = "the nested type ";

    internal static HashSet<string> TopLevel(List<GesPlanType> types, List<(string Name, List<string> Tags)> sets, List<GesLayoutNetwork>? networks = null)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var type in types)
            if (!type.IsItem) names.Add(type.Name);
        foreach (var (name, _) in sets) names.Add(name);
        foreach (var network in networks ?? []) names.Add(network.Name);
        return names;
    }

    // `hidden` holds the first components of namespaces that code inside the type names, which a nested type must not hide.
    internal static void Unique(string scope, List<(string Name, string Origin)> names, ICollection<string> topLevel, List<string>? hidden = null)
    {
        Unique(scope, names);
        foreach (var (name, origin) in names)
        {
            if (origin.StartsWith(NestedTypeOrigin, System.StringComparison.Ordinal))
            {
                if (topLevel.Contains(name))
                    throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{scope}', {origin} is generated as '{name}', which hides the top-level type of that name.");
                if (hidden is not null && hidden.Contains(name))
                    throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{scope}', {origin} is generated as '{name}', which hides the namespace '{name}' through which the generated code names types.");
            }

            if (IsRuntimeName(name))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{scope}', {origin} is generated as '{name}', a name of the runtime types that generated code uses.");
        }
    }

    // Generated Swift names these standard-library and runtime types without qualification, so a type of the same name in
    // the namespace would hide them; Type, Any, AnyObject, Protocol and Self cannot name a nested type at all. Generated C#
    // qualifies the platform types it uses with global::, so only the runtime's names are reserved there.
    private static readonly string[] SwiftReserved =
    [
        "Any", "AnyObject", "Array", "Bool", "CaseIterable", "Codable", "Double", "Equatable", "Error", "GameEventScriptRuntime", "Hashable", "Hasher",
        "Identifiable", "Int", "Int32", "Int64", "OptionSet", "Protocol", "Result", "Self", "Sendable", "String", "Swift", "Type", "UInt16", "UInt64",
        "UInt8", "UTF8", "UnsafeMutableRawBufferPointer", "UnsafeRawBufferPointer", "Void"
    ];

    // The runtime types that generated code names without qualification, in C#, Swift or TypeScript, which no generated type
    // may take. Schemas other than GES's own cannot declare names that begin with Ges and an uppercase letter at all
    // (schema.reservedName); GES's own schemas, such as the build schema, may take every other such name. The generator tests
    // require every such name of the checked-in generated code to be listed.
    private static readonly HashSet<string> RuntimeNames = new(System.StringComparer.Ordinal)
    {
        "GesApiError", "GesBitReader", "GesBitWriter", "GesBoundNetwork", "GesBoundSchema", "GesBox", "GesBytecodeTypeKind",
        "GesChangeIssue", "GesChangeRequest", "GesClock", "GesCompensationRequest", "GesComputed", "GesComputedValue",
        "GesDataList", "GesDataMap", "GesDataValue", "GesDate", "GesDateTime", "GesDisc", "GesDocumentError", "GesDocumentException", "GesDocumentFormat", "GesDuration",
        "GesExternalTypeCatalog", "GesExternalTypeConstructor", "GesExternalTypeConstructorCall",
        "GesExternalTypeConstructorDefinition", "GesExternalTypeConstructorReference", "GesExternalTypeDefinition",
        "GesExternalTypeFieldDefinition", "GesExternalTypeParameterDefinition", "GesExternalTypeRegistry", "GesExternalValue",
        "GesHandle", "GesHandleAuthority", "GesHandleEnumeration", "GesHandleError", "GesHandleException",
        "GesHandleResolveBatch", "GesHandleResolveCall", "GesHandleResolver", "GesHandleType", "GesHandlerSet", "GesHash20",
        "GesHash32", "GesInstant", "GesMessageArgument", "GesMessageArguments", "GesMessageFormatError", "GesMessageModel", "GesMessageModelReader", "GesMessageSignature", "GesMessageTags", "GesModel", "GesModelFailure", "GesModelReader",
        "GesNetworkAddress", "GesNetworkCache", "GesNetworkClientEnd", "GesNetworkConnection", "GesNetworkConnector", "GesNetworkEndEvent",
        "GesNetworkEndEventKind", "GesNetworkOptions", "GesNetworkSecurity", "GesNetworkSendStatus", "GesNetworkServerEnd",
        "GesPoint", "GesPoly", "GesQuantityUnit", "GesRecordFieldKind", "GesRecordShape", "GesRecordSource", "GesSchema", "GesSchemaDocument", "GesSchemaError", "GesSchemaException",
        "GesSchemaParameters", "GesSchemaSet", "GesSchemaSource", "GesSchemaValues", "GesSourceLocation", "GesStore",
        "GesStoreEntry", "GesStoreError", "GesStoreException", "GesStoreFiles", "GesStoreRemoval", "GesStoreRoot",
        "GesStoreSource", "GesStoreSourceRoot", "GesTag", "GesTagSet", "GesTime", "GesTransactionReason", "GesTypeReference", "GesTypes", "GesValue",
        "GesValueMap", "GesVector", "GesWireError", "GesWireException", "GesWireRules", "GesYearMonth", "GesYearWeek", "IGesExternalTypeCatalog",
        "IGesExternalTypeConstructor", "IGesExternalTypeRegistry", "IGesExternalValue", "IGesHandleResolver", "IGesHandleWaiter",
        "IGesMessageModel", "IGesModel", "IGesNetworkEndHandler", "IGesRecordSource", "IGesStoreFiles", "IGesStoreSource"
    };

    private static bool IsRuntimeName(string name) => RuntimeNames.Contains(name);

    // How many leading Swift namespace components another generation declares, which this one extends: the `extended` ones
    // that ExtendNamespace names, and those that the wire code shares with the models' namespace.
    internal static int Extended(List<string> space, int extended, List<string>? models)
    {
        if (models is null) return extended;
        var common = 0;
        while (common < space.Count && common < models.Count && space[common] == models[common]) common++;
        return System.Math.Max(extended, common);
    }

    // Reserves the `<Name>Wire` type of every packed wire root that the models declare, which holds its wire members beside the
    // records, so that no record or tag set takes that name.
    internal static void ReserveSharedRoots(GesSchemaLayout layout, List<GesPlanType> types, HashSet<string> names)
    {
        foreach (var type in types)
        {
            if (type.Layout.PackedWidth == 0 || !layout.Roots.Contains(type.Name)) continue;
            if (!names.Add(type.Name + "Wire"))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The wire members of the packed root '{type.Name}' take the name '{type.Name}Wire', which another type of the generation has.");
        }
    }

    // A Swift namespace declares its first component as an enum of the module, which must not hide a Swift type that generated
    // code names without qualification. Where wire code and models name each other's namespace (`role` names the side) from
    // inside records, whose members all begin with a lowercase letter, the first component begins with an uppercase one so
    // that no member hides it.
    internal static void CheckSwiftNamespace(List<string> space, string text, string? role)
    {
        if (space.Count == 0) return;
        if (System.Array.IndexOf(SwiftReserved, space[0]) >= 0)
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The namespace '{text}' starts with '{space[0]}', the name of a Swift type that generated code uses.");
        if (role is not null && space[0][0] is not (>= 'A' and <= 'Z'))
            throw new GesGeneratorException(
                GesGeneratorException.InvalidNamespace,
                $"The namespace '{text}' of the {role} starts with a lowercase letter; wire code and models name each other's namespace from inside records, whose members would hide it.");
    }

    // Swift wire code that shares packed types names the models' types through their namespace from inside its own, where a
    // declared wire type of the name of the namespace's first component would hide it.
    internal static void CheckModelsRoot(string root, ICollection<string> declared)
    {
        if (declared.Contains(root))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The wire type '{root}' hides the models' namespace '{root}', through which the wire code names their types.");
    }

    // The types declared beside the records must not take a name that the generated code uses for another type.
    internal static void CheckTopLevel(ICollection<string> names, bool swift)
    {
        var sorted = new List<string>(names);
        sorted.Sort(GesText.ScalarComparer);
        foreach (var name in sorted)
        {
            if (IsRuntimeName(name))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The type '{name}' takes a name of the runtime types that generated code uses.");
            if (swift && System.Array.IndexOf(SwiftReserved, name) >= 0)
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The type '{name}' takes a name of a Swift type that generated code uses.");
        }
    }

    internal static void Unique(string scope, List<(string Name, string Origin)> names)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, origin) in names)
        {
            if (seen.TryGetValue(name, out var first))
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{scope}', {first} and {origin} are both generated as '{name}'.");
            seen.Add(name, origin);
        }
    }

    // A string literal that stays within printable ASCII: other characters become escapes, \uXXXX or \UXXXXXXXX in C#
    // and \u{X} in Swift, so that both ports write identical text whatever a source holds.
    // A let as a code literal: a whole value for an integer, otherwise its exact decimal, which C# and Swift round alike.
    internal static string ConstantValue(GesLayoutConstant constant)
    {
        if (!constant.Integer) return Decimal(constant.Significand, constant.Exponent);
        var value = constant.Significand;
        for (var exponent = 0; exponent < constant.Exponent; exponent++) value *= 10;
        return value.ToString(CultureInfo.InvariantCulture);
    }

    // A let as its source declares it, for generated documentation: a Percentage in percent, a Quantity with its symbol.
    internal static string ConstantSource(GesLayoutConstant constant)
        => $"let {constant.Name} be {Decimal(constant.Significand, constant.Exponent + (constant.Suffix == "%" ? 2 : 0))}{constant.Suffix}";

    // Plain digits within 18 places of the point, otherwise <significand>e<exponent>.
    internal static string Decimal(long significand, int exponent)
    {
        var text = significand.ToString(CultureInfo.InvariantCulture);
        var sign = significand < 0 ? "-" : "";
        var digits = significand < 0 ? text.Substring(1) : text;
        if (exponent >= 0 && digits.Length + exponent <= 18) return sign + digits + new string('0', exponent);
        if (exponent < 0 && -exponent <= 18)
        {
            var point = digits.Length + exponent;
            return sign + (point > 0 ? digits.Substring(0, point) + "." + digits.Substring(point) : "0." + new string('0', -point) + digits);
        }

        return sign + digits + "e" + exponent.ToString(CultureInfo.InvariantCulture);
    }

    // The call that parses the embedded sources: GES's own schemas parse through the runtime's internal entry, which only
    // GES's own assemblies and Swift modules that import its Builtin SPI reach.
    internal static string ParseCall(bool builtin, bool swift)
        => swift ? builtin ? "try GesSchemaSet(builtinSources: [" : "try GesSchemaSet(sources: ["
            : builtin ? "GesSchemaSet.ParseBuiltin(" : "GesSchemaSet.Parse(";

    // The C# expression of a static field that its first reader fills. Threads that read it first at once each make a value,
    // of which the exchange keeps one for all: schemas of two parsed sets are different schemas. The volatile read makes the
    // value's content visible with the reference on every memory model.
    internal static string Once(string field, string value) => OnceStart(field) + value + OnceEnd(field);

    // `Once` around a parse call over several lines, which ends after the last source with `ParseOnceEnd`.
    internal static string ParseOnce(bool builtin) => OnceStart("__set") + ParseCall(builtin, false);

    internal static readonly string ParseOnceEnd = "})))" + OnceEnd("__set") + ";";

    private static string OnceStart(string field) => $"global::System.Threading.Volatile.Read(ref {field}) ?? global::System.Threading.Interlocked.CompareExchange(ref {field}, ";

    private static string OnceEnd(string field) => $", null) ?? {field}!";

    // The Swift import of the runtime, with the SPI that parses GES's own schemas where the generated code embeds them.
    internal static string RuntimeImport(bool builtin) => builtin ? "@_spi(Builtin) import GameEventScriptRuntime" : "import GameEventScriptRuntime";

    internal static string Literal(string text, bool swift)
    {
        var result = new StringBuilder("\"");
        for (var index = 0; index < text.Length; index++)
        {
            int scalar = text[index];
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])) scalar = char.ConvertToUtf32(text[index], text[++index]);
            switch (scalar)
            {
                case '\\': result.Append("\\\\"); break;
                case '"': result.Append("\\\""); break;
                case '\t': result.Append("\\t"); break;
                case '\r': result.Append("\\r"); break;
                case '\n': result.Append("\\n"); break;
                case >= 0x20 and < 0x7F: result.Append((char)scalar); break;
                default:
                    var hex = scalar.ToString("X", CultureInfo.InvariantCulture);
                    result.Append(swift ? "\\u{" + hex + "}" : scalar > 0xFFFF ? "\\U" + hex.PadLeft(8, '0') : "\\u" + hex.PadLeft(4, '0'));
                    break;
            }
        }

        return result.Append('"').ToString();
    }

    // The FNV-1a 64 hash of a text's UTF-8 bytes in lowercase hex, which names a helper type uniquely per generated file.
    internal static string Hash(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var value in Encoding.UTF8.GetBytes(text)) hash = unchecked((hash ^ value) * 1099511628211UL);
        return GesSchemaLayoutJson.Hex(hash);
    }

    // The suffix of helper type names: unique per single file, and for split output stable across schema and root changes, so
    // that a change touches only the files of the declarations it changes. Split code of one namespace is one generation.
    internal static string Suffix(string header, GesSchemaGenerateOptions options)
        => Hash(options.Split == GesSchemaSplit.None ? header : "split\n" + options.Namespace);

    internal static string Header(GesSchemaLayout layout)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated>\n");
        text.Append("//     Generated by `ges schema generate` from ").Append(layout.Roots.Count == 1 ? "the root " : "the roots ").Append(string.Join(", ", layout.RootNames)).Append(".\n");
        text.Append("//     Do not edit it; generate it again when a schema or a parameter changes.\n");
        foreach (var parameter in layout.Parameters)
            text.Append("//     Parameter ").Append(parameter.Name).Append(" = ").Append(parameter.Value).Append(parameter.Unit == "none" ? "" : " " + parameter.Unit).Append(".\n");
        foreach (var root in layout.Roots)
        {
            var (hash, binding) = layout.RootHashes(root);
            text.Append("//     ").Append(layout.RootName(root)).Append(binding is { } bindingHash
                ? ": schema hash " + GesSchemaLayoutJson.Hex(hash) + ", binding hash " + GesSchemaLayoutJson.Hex(bindingHash)
                : ": network hash " + GesSchemaLayoutJson.Hex(hash)).Append(".\n");
        }

        text.Append("// </auto-generated>\n");
        return text.ToString();
    }

    // Writes code with four spaces of indentation per level.
    internal sealed class Code
    {
        private readonly StringBuilder _text = new();
        private int _depth;

        internal Code(int depth = 0) => _depth = depth;

        internal int Depth => _depth;

        internal void Line(string line)
        {
            if (line.Length > 0) _text.Append(' ', _depth * 4).Append(line);
            _text.Append('\n');
        }

        internal void Blank() => _text.Append('\n');

        internal void Open(string line)
        {
            Line(line);
            _depth++;
        }

        // Indents the following lines, after a line that Close wrote, such as `} else {`.
        internal void Indent() => _depth++;

        // Ends an indentation that Indent began, without writing a line.
        internal void Dedent() => _depth--;

        internal void Close(string line = "}")
        {
            _depth--;
            Line(line);
        }

        internal void Raw(string text) => _text.Append(text);

        public override string ToString() => _text.ToString();
    }
}
