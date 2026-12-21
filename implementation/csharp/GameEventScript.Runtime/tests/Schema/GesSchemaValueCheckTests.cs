// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Schema;

// The direct check of a state value (GesSchemaValueCheck) accepts exactly the states the document check accepts after printing
// them and reading them back, and yields the same state (specs/HostRuntime.md#handles): random and mutated Records of every
// record schema of the generation corpus run through both, the document round trip serving as the oracle.
[TestClass]
public sealed class GesSchemaValueCheckTests
{
    private const int ValuesPerSchema = 400;

    [TestMethod]
    public void TheDirectCheckAgreesWithTheDocumentRoundTrip()
    {
        var root = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "SchemaGeneration");
        var groups = Directory.GetFiles(root, "*.gess").Select(file => new[] { file })
            .Concat(Directory.GetDirectories(root).Select(directory => Directory.GetFiles(directory, "*.gess", SearchOption.AllDirectories)))
            .Where(group => group.Length > 0);
        var random = new Random(1601);
        var compared = 0;
        var accepted = 0;
        var failures = new List<string>();
        foreach (var group in groups)
        {
            var sources = group.Select(file => new GesSchemaSource(Path.GetFileName(file), File.ReadAllText(file))).ToList();
            GesSchemaSet plain;
            try
            {
                plain = GesSchemaSet.Parse([.. sources]);
            }
            catch (GesSchemaException)
            {
                continue;
            }

            var declarations = plain.Schemas.Select(schema => schema.Declaration)
                .Where(declaration => declaration.Kind == GesSchemaKind.Schema && !declaration.Abstract && !declaration.IsProjection && declaration.Fields.Length > 0)
                .ToList();
            var handles = string.Join("\n", declarations.Select((declaration, index) => $"handle @Check{index} of :{declaration.Name} with id :Number integer between 0 and 9"));
            GesSchemaSet set;
            try
            {
                set = GesSchemaSet.Parse([.. sources, new GesSchemaSource("checks.gess", handles)]);
            }
            catch (GesSchemaException)
            {
                continue;
            }

            for (var index = 0; index < declarations.Count; index++)
            {
                var type = set.HandleTypes.Single(candidate => candidate.Name == $"Check{index}");
                var declaration = type.Resolved.State!;
                // Dependent fields are checked against their anchors only in documents (specs/Schemas.md#dependent-fields).
                if (Dependent(declaration, [])) continue;
                for (var sample = 0; sample < ValuesPerSchema; sample++)
                {
                    var record = Mutate(random, Record(random, declaration, 0), declaration);
                    var expected = RoundTrip(type, record);
                    var actual = GesHandleStates.Normalized(type, record);
                    compared++;
                    if (expected is not null) accepted++;
                    if (!Agrees(type, expected, actual) && failures.Count < 10)
                        failures.Add($"{Path.GetFileName(group[0])} :{declaration.Name}: {Text(record)} → expected {Text(expected)}, got {Text(actual)}");
                }
            }
        }

        Assert.IsEmpty(failures, string.Join("\n", failures));
        Assert.IsGreaterThan(1000, compared);
        Assert.IsGreaterThan(compared / 10, accepted, $"{accepted} of {compared} accepted");
        Assert.IsLessThan(compared - compared / 10, accepted, $"{accepted} of {compared} accepted");
    }

    // Whether a record reaches a field whose document check depends on another field.
    private static bool Dependent(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> seen)
        => seen.Add(declaration) && declaration.Fields.Any(field => field.Alternatives.Any(alternative => Dependent(alternative, seen)));

    private static bool Dependent(GesResolvedType type, HashSet<GesResolvedDeclaration> seen)
        => type.Anchor != GesSchemaAnchorKind.None || type.Kind == GesSchemaTypeKind.Dependent
        || (type.Element ?? []).Any(element => Dependent(element, seen)) || (type.Reference is { } reference && Dependent(reference, seen));

    // The check through text that the direct check replaces: the Record printed as a document, read back, checked against its
    // schema and normalized, or null when any step fails.
    private static GesValue? RoundTrip(GesHandleType type, GesValue record)
    {
        var declaration = type.Resolved.State!;
        if (record.ObjectValue is not GesCustomObject || record.CustomTypeName != declaration.Name) return null;
        try
        {
            var text = new GesDocument(ShapeDocuments(declaration, record, type.Declarations)).Print();
            var syntax = GesDocumentReader.Read(text);
            var value = GesDocumentReading.Read(text, syntax, out _);
            if (GesSchemaDocumentCheck.Failing(text, syntax.Root!, declaration, null, out var chosen) is not null) return null;
            return GesSchemaValues.NormalizeState(declaration, GesSchemaValues.DocumentShapes(declaration, value, chosen), "", type.Declarations);
        }
        catch (Exception exception) when (exception is ArgumentException or GesDocumentException or GesWireException)
        {
            return null;
        }
    }

    // Geometry values are external values, equal only to themselves, so states compare as the documents they print.
    private static bool Agrees(GesHandleType type, GesValue? expected, GesValue? actual)
        => expected is null ? actual is null : actual is not null && Printed(type, expected.Value) == Printed(type, actual.Value);

    private static string Printed(GesHandleType type, GesValue state)
        => new GesDocument(ShapeDocuments(type.Resolved.State!, state, type.Declarations)).Print();

    private static string Text(GesValue? value) => value is null ? "(fails)" : value.Value.ToString();

    // A Record of the schema whose fields mostly fit it.
    private static GesValue Record(Random random, GesResolvedDeclaration declaration, int depth)
    {
        var keys = new List<string>();
        var values = new List<GesValue>();
        foreach (var field in declaration.Fields)
        {
            // A field with a default, an optional one or one that takes Nothing may be left out.
            if (!GesSchemaRules.Required(field) && random.Next(3) == 0) continue;
            keys.Add(field.Name);
            values.Add(Value(random, field.Alternatives[random.Next(field.Alternatives.Length)], depth + 1));
        }

        return GesValue.GesRecord(declaration.Name, keys.ToArray(), values.ToArray());
    }

    private static GesValue Value(Random random, GesResolvedType type, int depth)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: return GesValue.GesBoolean(random.Next(2) == 0);
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Quantity:
            {
                var number = Number(random, type.Constraints);
                if (type.Constraints.Integer || random.Next(4) == 0)
                    return GesValue.GesInteger((long)Math.Round(number), type.Unit);
                return GesValue.GesFloat(number, type.Unit);
            }
            case GesSchemaTypeKind.Percentage: return GesValue.GesPercentage(Number(random, type.Constraints));
            case GesSchemaTypeKind.Point: return GesValue.GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"), type.Unit);
            case GesSchemaTypeKind.Vector: return GesValue.GesVector(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"), type.Unit);
            case GesSchemaTypeKind.Box:
            {
                var lower = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"));
                var upper = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"));
                return random.Next(3) == 0
                    ? GesValue.GesMap(["lower", "upper"], [lower.ToValue(type.Unit), upper.ToValue(type.Unit)])
                    : new GesBox(lower, upper).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Disc:
            {
                var center = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), 0);
                var radius = Math.Abs(Axis(random, type, "radius"));
                return random.Next(3) == 0
                    ? GesValue.GesMap(["center", "radius"], [center.ToValue(type.Unit), GesValue.GesFloat(radius, type.Unit)])
                    : new GesDisc(center, radius).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Poly:
            {
                var count = random.Next(3, (int)Math.Min(type.Max ?? 6, 6) + 1);
                var points = Enumerable.Range(0, count).Select(_ => new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), 0)).ToArray();
                return random.Next(3) == 0 ? GesValue.GesList(points.Select(point => point.ToValue(type.Unit)).ToArray()) : new GesPoly(points).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Tag:
                return GesValue.GesTag(type.Tags is { Length: > 0 } tags ? tags[random.Next(tags.Length)] : "alpha");
            case GesSchemaTypeKind.Text: return GesValue.GesText(new string('t', random.Next((int)Math.Min(type.Max ?? 8, 8) + 1)));
            case GesSchemaTypeKind.Bytes: return GesValue.GesBytes(new byte[random.Next((int)Math.Min(type.Max ?? 4, 4) + 1)]);
            case GesSchemaTypeKind.List:
            {
                var element = type.Element;
                var count = type.Exact ? (int)type.Max!.Value : random.Next((int)Math.Min(type.Max ?? 3, 3) + 1);
                if (element is null || depth > 4) return GesValue.GesList([]);
                return GesValue.GesList(Enumerable.Range(0, count).Select(_ => Value(random, element[random.Next(element.Length)], depth + 1)).ToArray());
            }
            case GesSchemaTypeKind.Reference when type.Reference is { } reference:
            {
                if (depth > 4 || reference.Kind != GesSchemaKind.Schema || reference.Abstract) return default;
                var record = Record(random, reference, depth);
                return random.Next(4) == 0 ? GesValue.GesMap(record.AsMap()!) : record;
            }
            case GesSchemaTypeKind.Handle: return GesValue.GesHandle(Handle(random, type.Handle!, type.Versioned));
            case GesSchemaTypeKind.Map when type.Handle is { } key && type.Element is { } values:
            {
                var count = random.Next((int)Math.Min(type.Max ?? 3, 3) + 1);
                var entries = new Dictionary<GesHandle, GesValue>();
                for (var index = 0; index < count; index++) entries[Handle(random, key, false)] = Value(random, values[random.Next(values.Length)], depth + 1);
                return GesValue.GesMapOfKeys(entries.Keys.Select(GesValue.GesHandle).ToArray(), entries.Values.ToArray());
            }
            case GesSchemaTypeKind.Map: return GesValue.GesMap(["a"], [GesValue.GesInteger(1)]);
            case GesSchemaTypeKind.Flags:
            {
                var members = type.Tags!.Where(_ => random.Next(2) == 0).ToArray();
                return GesValue.GesMap(members, members.Select(_ => GesValue.GesBoolean(random.Next(2) == 0)).ToArray());
            }
            case GesSchemaTypeKind.Dice: return GesValue.GesDice([1 + random.Next(6), 1 + random.Next(6)]);
            default: return default;
        }
    }

    private static GesHandle Handle(Random random, GesResolvedHandle type, bool versioned)
    {
        GesValue Key(GesResolvedType key) => key.Kind == GesSchemaTypeKind.Text ? GesValue.GesText("k" + random.Next(4)) : GesValue.GesInteger((long)Math.Round(Number(random, key.Constraints)));
        var root = type.Root ?? type;
        var version = !versioned ? default
            : root.VersionOwner.Revision is not null ? GesValue.GesInteger(random.Next(1, 9))
            : GesValue.GesBytes(new byte[root.VersionOwner.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32]);
        if (type.Root is null) return version.IsNothing ? GesHandle.Create(type.Name, Key(type.Id)) : GesHandle.Create(type.Name, Key(type.Id), version);
        var rootHandle = version.IsNothing || type.IsKeyed ? GesHandle.Create(type.Root.Name, Key(type.Root.Id)) : GesHandle.Create(type.Root.Name, Key(type.Root.Id), version);
        var part = type.HasPart ? Key(type.Id) : default;
        return type.IsKeyed
            ? GesHandle.CreateKeyed(type.Name, rootHandle, part, version)
            : GesHandle.CreateAttached(type.Name, rootHandle, part);
    }

    private static double Number(Random random, GesResolvedConstraints constraints)
    {
        var lower = constraints.Lower is { IsParameter: false } low ? double.Parse(low.Value.Canonical, System.Globalization.CultureInfo.InvariantCulture) : -50;
        var upper = constraints.Upper is { IsParameter: false } high ? double.Parse(high.Value.Canonical, System.Globalization.CultureInfo.InvariantCulture) : 50;
        if (upper - lower > 1e6) upper = lower + 1e6;
        var number = lower + random.NextDouble() * (upper - lower);
        return constraints.Integer ? Math.Round(number) : number;
    }

    private static double Axis(Random random, GesResolvedType type, string axis)
    {
        if (type.Axes is not { } axes) return axis == "z" ? 0 : random.Next(-5, 6);
        var declared = Array.Find(axes, candidate => candidate.Axis == axis);
        return declared is null ? 0 : Number(random, declared.Constraints);
    }

    // One change to a Record in most samples: a field dropped, retyped, set to Nothing, a Nothing-valued number or out of
    // range, an unknown field added, or the Record renamed or turned into a Map.
    private static GesValue Mutate(Random random, GesValue record, GesResolvedDeclaration declaration)
    {
        var map = record.AsMap()!;
        var keys = Enumerable.Range(0, map.Length).Select(map.KeyAt).ToList();
        var values = Enumerable.Range(0, map.Length).Select(map.ValueAt).ToList();
        var choice = random.Next(12);
        var at = keys.Count == 0 ? -1 : random.Next(keys.Count);
        switch (choice)
        {
            case 0 when at >= 0:
                keys.RemoveAt(at);
                values.RemoveAt(at);
                break;
            case 1 when at >= 0: values[at] = GesValue.GesText("wrong"); break;
            case 2 when at >= 0: values[at] = default; break;
            case 3 when at >= 0: values[at] = GesValue.GesFloat(double.NaN, values[at].ValueUnit); break;
            case 4 when at >= 0: values[at] = GesValue.GesInteger(1_000_000_000, values[at].ValueUnit); break;
            case 5:
                keys.Add("unknownField");
                values.Add(GesValue.GesInteger(1));
                break;
            case 6: return GesValue.GesRecord(declaration.Name + "Other", keys.ToArray(), values.ToArray());
            case 7: return GesValue.GesMap(keys.ToArray(), values.ToArray());
            case 8 when at >= 0: values[at] = Nested(random, values[at]); break;
        }

        return GesValue.GesRecord(declaration.Name, keys.ToArray(), values.ToArray());
    }

    // A change inside a nested Record or List: its first field or element dropped or set to Nothing.
    private static GesValue Nested(Random random, GesValue value)
    {
        if (value.ValueKind == GesBytecodeTypeKind.List && value.AsList().Length > 0)
        {
            var slice = value.AsList();
            var items = new GesValue[slice.Length];
            for (var index = 0; index < items.Length; index++) items[index] = slice[index];
            items[random.Next(items.Length)] = random.Next(2) == 0 ? default : GesValue.GesText("x");
            return GesValue.GesList(items);
        }

        if (value.AsMap() is { Length: > 0 } map && value.ExternalValue is null)
        {
            var keys = Enumerable.Range(0, map.Length).Select(map.KeyAt).ToArray();
            var values = Enumerable.Range(0, map.Length).Select(map.ValueAt).ToArray();
            values[random.Next(values.Length)] = random.Next(2) == 0 ? default : GesValue.GesFloat(double.NaN);
            return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);
        }

        return value;
    }

    // The Box, Poly and Disc values of a Record where its schema declares that shape, written as the document forms DocumentShapes
    // reads back, so that a state prints as a document, as the host printed state answers before it checked them directly;
    // a shape where the schema declares none stays external, which a document cannot print. A map with a key that is no Text
    // stays as it is: it holds no fields, and its keys keep their kind for the check that rejects it.
    private static GesValue ShapeDocuments(GesResolvedDeclaration schema, GesValue value, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        if (value.ExternalValue is not null || value.AsMap() is not { } map) return value;
        for (var index = 0; index < map.Length; index++)
        {
            if (map.KeyValueAt(index).ValueKind != GesBytecodeTypeKind.Text) return value;
        }

        var keys = new string[map.Length];
        var values = new GesValue[map.Length];
        for (var index = 0; index < map.Length; index++)
        {
            keys[index] = map.KeyAt(index);
            var entry = map.ValueAt(index);
            var field = Array.Find(schema.Fields, candidate => candidate.Name == keys[index]);
            values[index] = field is null ? entry : ShapeDocument(field.Alternatives, entry, declarations);
        }

        return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);
    }

    private static GesValue ShapeDocument(GesResolvedType[] alternatives, GesValue value, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        if (value.ExternalValue is { } external)
        {
            foreach (var type in alternatives)
            {
                switch (external)
                {
                    case GesGeometryLibrary.BoxValue box when type.Kind == GesSchemaTypeKind.Box:
                        return GesValue.GesMap(["lower", "upper"], [box.Box.Min.ToValue(box.Unit), box.Box.Max.ToValue(box.Unit)]);
                    case GesGeometryLibrary.PolyValue poly when type.Kind == GesSchemaTypeKind.Poly:
                        var points = new GesValue[poly.Poly.Points.Count];
                        for (var index = 0; index < points.Length; index++) points[index] = poly.Poly.Points[index].ToValue(poly.Unit);
                        return GesValue.GesList(points);
                    case GesGeometryLibrary.DiscValue disc when type.Kind == GesSchemaTypeKind.Disc:
                        return GesValue.GesMap(["center", "radius"], [disc.Disc.Center.ToValue(disc.Unit), GesValue.GesFloat(disc.Disc.Radius, disc.Unit)]);
                }
            }

            return value;
        }

        foreach (var type in alternatives)
        {
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Reference when type.Reference is { } reference && value.AsMap() is not null:
                {
                    var declaration = reference;
                    if (value.CustomTypeName is { } name && name != reference.Name && declarations.TryGetValue(name, out var named)) declaration = named;
                    return ShapeDocuments(declaration, value, declarations);
                }
                case GesSchemaTypeKind.List when type.Element is { } element && value.ValueKind == GesBytecodeTypeKind.List:
                {
                    var items = value.AsList();
                    var shaped = new GesValue[items.Length];
                    for (var index = 0; index < shaped.Length; index++) shaped[index] = ShapeDocument(element, items[index], declarations);
                    return GesValue.GesList(shaped);
                }
                case GesSchemaTypeKind.Map when type.Element is { } element && value.AsMap() is { } entries && value.CustomTypeName is null:
                {
                    var keys = new GesValue[entries.Length];
                    var shaped = new GesValue[entries.Length];
                    for (var index = 0; index < keys.Length; index++)
                    {
                        keys[index] = entries.KeyValueAt(index);
                        shaped[index] = ShapeDocument(element, entries.ValueAt(index), declarations);
                    }

                    return GesValue.GesMapOfKeys(keys, shaped);
                }
            }
        }

        return value;
    }
}
