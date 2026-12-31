// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.CSharpBridge;

/// <summary>Attributed extensions follow the same rules as the Swift macros: the same declarations give the same signatures,
/// conversions, units and failure results.</summary>
[TestClass]
public sealed class GesBridgeExtensionAttributeTests
{
    [GesExtension("navigation")]
    private static class NavigationExtensions
    {
        [GesFunction("destination", GesQuantityUnit.UnitMeter)]
        public static GesPoint? Destination(
            [GesParam("from", GesBytecodeTypeKind.Point, GesQuantityUnit.UnitMeter)] GesPoint from,
            [GesParam("bearing", GesBytecodeTypeKind.Float)] double bearing,
            [GesParam("distance", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitMeter)] double distance)
        {
            // East for 90°, otherwise north: enough to show the conversions.
            var point = from + (bearing == 90 ? new GesVector(distance, 0) : new GesVector(0, distance));
            return point.IsFinite ? point : null;
        }

        [GesFunction("gap")]
        public static double Gap([GesParam("_", GesBytecodeTypeKind.Point, GesQuantityUnit.UnitMeter)] GesPoint a, [GesParam("_", GesBytecodeTypeKind.Point, GesQuantityUnit.UnitMeter)] GesPoint b)
            => a.DistanceTo(b);

        [GesPredicate("isFar")]
        public static bool? IsFar([GesParam("value", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitMeter)] double value) => double.IsFinite(value) ? value > 100 : null;

        [GesFunction("kind")]
        public static string Kind([GesParam("_", "Value")] GesValue value) => value.ValueKind.ToString();

        [GesFunction("fail")]
        public static double Fail() => throw new InvalidOperationException("deliberate");
    }

    [GesExtension("calendar")]
    private static class CalendarExtensions
    {
        [GesFunction("dayAfter")]
        public static GesDate? DayAfter([GesParam("_", "Date")] GesDate date) => GesDate.FromDayCount(date.DayCount + 1);

        [GesFunction("length")]
        public static GesDuration Length([GesParam("_", "Duration")] GesDuration duration) => duration;
    }

    [GesExtension("game")]
    private sealed class GameExtensions
    {
        public int Damage { get; private set; }

        [GesFunction("damage")]
        public int AddDamage([GesParam("_", GesBytecodeTypeKind.Float)] int amount) => Damage += amount;

        [GesFunction("twice")]
        public static int Twice([GesParam("_", GesBytecodeTypeKind.Float)] int value) => value * 2;
    }

    [GesExtension("strict")]
    private static class StrictExtensions
    {
        [GesFunction("whole")]
        public static long Whole([GesParam("_", GesBytecodeTypeKind.Float)] long value) => value;

        [GesFunction("real")]
        public static double Real([GesParam("_", GesBytecodeTypeKind.Float)] double value) => value;

        [GesFunction("truth")]
        public static bool Truth([GesParam("_", GesBytecodeTypeKind.Boolean)] bool value) => value;

        [GesFunction("maybe")]
        public static string Maybe([GesParam("_", GesBytecodeTypeKind.Float)] long? value) => value is { } present ? "value " + present : "none";
    }

    // A GesRandomGenerator parameter receives the call's generator in any position and is no script argument.
    [GesExtension("arena")]
    private static class ArenaExtensions
    {
        [GesFunction("first")]
        public static string First(GesRandomGenerator random, [GesParam("count", GesBytecodeTypeKind.Float)] int count) => Draw(random, count, 0);

        [GesFunction("middle")]
        public static string Middle([GesParam("count", GesBytecodeTypeKind.Float)] int count, GesRandomGenerator random, [GesParam("_", GesBytecodeTypeKind.Float)] double offset)
            => Draw(random, count, offset);

        [GesFunction("spawnSpots")]
        public static string SpawnSpots(
            [GesParam("count", GesBytecodeTypeKind.Float)] int count,
            [GesParam("margin", GesBytecodeTypeKind.Float)] double margin,
            [GesParam("spacing", GesBytecodeTypeKind.Float)] double spacing,
            GesRandomGenerator random)
            => Draw(random, count, margin + spacing);

        [GesFunction("only")]
        public static long Only(GesRandomGenerator random) => random.NextInclusiveInteger(1, 1000);

        [GesFunction("withCall")]
        public static bool WithCall(
            GesExtensionCall call,
            [GesParam("_", GesBytecodeTypeKind.Float)] int a,
            [GesParam("_", GesBytecodeTypeKind.Float)] int b,
            [GesParam("_", GesBytecodeTypeKind.Float)] int c,
            GesRandomGenerator random,
            [GesParam("_", GesBytecodeTypeKind.Float)] int d)
            => ReferenceEquals(call.Random, random) && a + b + c + d == 10;

        public static string Draw(GesRandomGenerator random, int count, double offset)
            => string.Join(",", Enumerable.Range(0, count).Select(_ => (random.NextInclusiveInteger(1, 1000) + offset).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    [GesExtension("twice")]
    private static class TwoGeneratorsExtensions
    {
        [GesFunction("draw")]
        public static long Draw(GesRandomGenerator first, GesRandomGenerator second) => first.NextInclusiveInteger(1, 6) + second.NextInclusiveInteger(1, 6);
    }

    [GesExtension("described")]
    private static class DescribedGeneratorExtensions
    {
        [GesFunction("draw")]
        public static long Draw([GesParam("random", "Value")] GesRandomGenerator random) => random.NextInclusiveInteger(1, 6);
    }

    [GesExtension("randomPredicate")]
    private static class RandomPredicateExtensions
    {
        [GesPredicate("lucky")]
        public static bool Lucky([GesParam("_", GesBytecodeTypeKind.Float)] double value, GesRandomGenerator random) => random.NextFloat(0, 1) < value;
    }

    [GesExtension("host")]
    private static class HostNamespaceExtensions
    {
        [GesFunction("storage")]
        public static long Storage() => 0;
    }

    [GesExtension("host.time")]
    private static class NestedHostNamespaceExtensions
    {
        [GesFunction("zone")]
        public static long Zone() => 0;
    }

    [GesExtension("navigation.core")]
    private static class NestedNavigationExtensions
    {
        [GesFunction("half")]
        public static double Half([GesParam("value", GesBytecodeTypeKind.Float)] double value) => value / 2;

        [GesPredicate("isFar")]
        public static bool IsFar([GesParam("_", GesBytecodeTypeKind.Float)] double value) => value > 10;
    }

    [GesExtension("navigation..core")]
    private static class MalformedNamespaceExtensions
    {
        [GesFunction("half")]
        public static double Half([GesParam("value", GesBytecodeTypeKind.Float)] double value) => value / 2;
    }

    [GesExtension("wide")]
    private static class WideExtensions
    {
        [GesFunction("four")]
        public static long Four(
            [GesParam("a", GesBytecodeTypeKind.Float)] long a,
            [GesParam("b", GesBytecodeTypeKind.Float)] long b,
            GesRandomGenerator random,
            [GesParam("c", GesBytecodeTypeKind.Float)] long c,
            [GesParam("d", GesBytecodeTypeKind.Float)] long d) => 1000 * a + 100 * b + 10 * c + d + random.NextInclusiveInteger(0, 0);
    }

    [TestMethod]
    public void AnArgumentThatIsAFailureIsNullOrTheResult()
    {
        var (seen, _) = Run("let f be :Failure(#noPath, [a: 1])\nemit Seen(a: :strict.maybe(f), b: :strict.whole(f), c: :strict.whole('x'), d: f is :navigation.isFar)",
            GesBridgeExtensionRegistry.Create(typeof(StrictExtensions), typeof(NavigationExtensions)));
        var arguments = seen!.Arguments;
        Assert.AreEqual("none", arguments[0].AsText());
        Assert.AreEqual("noPath", arguments[1].FailureTag);
        Assert.AreEqual(1L, arguments[1].FailureDetails.AsMap()!.ValueAt(0).AsInteger());
        Assert.IsTrue(arguments[2].IsNothing && !arguments[2].IsFailure);
        Assert.AreEqual("noPath", arguments[3].FailureTag);
    }

    // What the scripts of this class call. The registries offer more, such as the generators they draw from.
    private static readonly GesSchemaSet Schemas = GesSchemaSet.Parse("""
        extension :navigation {
          function destination(from: :Point, bearing: :Number, distance: :Quantity(m)) → :Point(m) optional
          function gap(_ a: :Point(m) | :Number, _ b: :Point(m) | :Number) → :Number optional
          function kind(_ value: :Number) → :Text
          function fail() → :Number
          predicate isFar(_ value: :Number)
        }
        extension :navigation.core { function half(value: :Number) → :Number, predicate isFar(_ value: :Number) }
        extension :calendar { function dayAfter(_ date: :Number) → :Date optional, function length(_ duration: :Duration) → :Duration optional }
        extension :game { function damage(_ amount: :Number) → :Number optional, function twice(_ value: :Number) → :Number }
        extension :strict {
          function whole(_ value: :Number) → :Number optional
          function real(_ value: :Number) → :Number optional
          function truth(_ value: :Number) → :Boolean optional
          function maybe(_ value: :Number) → :Text
        }
        extension :arena {
          function first(count: :Number) → :Text optional
          function middle(count: :Number, _ offset: :Number) → :Text
          function spawnSpots(count: :Number, margin: :Number, spacing: :Number) → :Text optional
          function only() → :Number
          function withCall(_ a: :Number, _ b: :Number, _ c: :Number, _ d: :Number) → :Boolean
        }
        extension :wide { function four(a: :Number, b: :Number, c: :Number, d: :Number) → :Number }
        """);

    private static (GameEventScriptMessage? Seen, GesExecutionResult Result) Run(string body, IGesExtensionRegistry registry, long? seed = null)
    {
        var program = new GesProgramBuilder().WithSchemas(Schemas).WithImports(":navigation", ":navigation.core", ":calendar", ":game", ":strict", ":arena", ":wide").AddScript("on Start() {\n" + body + "\n}").Compile();
        var builder = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(registry);
        if (seed is { } value) builder.WithRandomSeed(value);
        var host = builder.Build().StartForTest();
        host.Load(program);
        GameEventScriptMessage? seen = null;
        host.Subscribe("Seen", ["a", "b", "c", "d"], (message, _) => seen = message);
        Assert.IsTrue(host.Receive(Create("Start")));
        var result = host.RunToCompletion();
        return (seen, result);
    }

    [TestMethod]
    public void DateAndTimeArgumentsAndResultsConvertExactly()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(CalendarExtensions));
        var (seen, result) = Run(
            "emit Seen(a: :calendar.dayAfter(:Date(\"2026-12-31\")), b: :calendar.length(:Duration(\"P1DT2H\")), c: :calendar.dayAfter(:Time(\"10:00\")), d: 0)",
            registry);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        Assert.AreEqual(GesDate.Parse("2027-01-01"), seen!.Arguments[0].AsDate());
        Assert.AreEqual(GesDuration.Parse("P1DT2H"), seen.Arguments[1].AsDuration());
        Assert.IsTrue(seen.Arguments[2].IsNothing, "A Time is no Date.");
    }

    [TestMethod]
    public void SignaturesConversionsAndUnits()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(NavigationExtensions));
        var (seen, result) = Run(
            "emit Seen(a: :navigation.destination(from: :Point(1m, 2m), bearing: 90, distance: 10m), b: :navigation.gap(:Point(0m, 0m), :Point(3m, 4m)), "
                + "c: :navigation.destination(from: :Point(1, 2), bearing: 90, distance: 10m), d: 150m is :navigation.isFar)",
            registry);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        var arguments = seen!.Arguments;
        Assert.AreEqual(new GesPoint(11, 2), GesPoint.FromValue(arguments[0], GesQuantityUnit.UnitMeter), "The declared result unit is attached.");
        Assert.AreEqual(5d, arguments[1].AsNumber());
        Assert.IsTrue(arguments[2].IsNothing, "A point of another unit converts to nothing.");
        Assert.IsTrue(arguments[3].AsBoolean());
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("navigation", "isFar", [GesMessageSignature.UnlabeledParameterName])), "A predicate takes one unlabeled argument.");
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("navigation", "destination", ["from", "bearing", "distance"])));
    }

    [TestMethod]
    public void RawValuesAndFaults()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(NavigationExtensions));
        var (seen, _) = Run("emit Seen(a: :navigation.kind(#x), b: :navigation.gap(1, 2), c: 'x' is :navigation.isFar, d: nothing)", registry);
        Assert.AreEqual("Tag", seen!.Arguments[0].AsText());
        Assert.IsTrue(seen.Arguments[1].IsNothing);
        Assert.IsTrue(seen.Arguments[2].IsNothing);
        var (failed, result) = Run("emit Seen(a: :navigation.fail(), b: 1, c: 2, d: 3)", registry);
        Assert.IsNull(failed);
        Assert.AreEqual("runtime.extensionCallFailed", result.Diagnostic?.Code, "An exception stays an extension fault.");
    }

    [TestMethod]
    public void ArgumentsConvertOnlyExactly()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(StrictExtensions));
        var (rejected, _) = Run("emit Seen(a: :strict.whole(2.7), b: :strict.whole(true), c: :strict.real(50%), d: :strict.truth(5))", registry);
        for (var index = 0; index < 4; index++) Assert.IsTrue(rejected!.Arguments[index].IsNothing, "A fraction, a Boolean, a Percentage and a number do not convert.");
        var (accepted, _) = Run("emit Seen(a: :strict.whole(3.0), b: :strict.real(2), c: :strict.maybe(nothing), d: :strict.maybe(4))", registry);
        Assert.AreEqual(3L, accepted!.Arguments[0].AsInteger());
        Assert.AreEqual(2d, accepted.Arguments[1].AsNumber());
        Assert.AreEqual("none", accepted.Arguments[2].AsText(), "Nothing reaches a nullable parameter as null.");
        Assert.AreEqual("value 4", accepted.Arguments[3].AsText());
    }

    [TestMethod]
    public void InstanceExtensionsRetainTheirInstance()
    {
        var game = new GameExtensions();
        var registry = GesBridgeExtensionRegistry.CreateBuilder().AddInstance(game).Build();
        var (seen, _) = Run("emit Seen(a: :game.damage(3), b: :game.damage(4), c: :game.twice(5), d: :game.damage(2m))", registry);
        Assert.AreEqual(3L, seen!.Arguments[0].AsInteger());
        Assert.AreEqual(7L, seen.Arguments[1].AsInteger());
        Assert.AreEqual(10L, seen.Arguments[2].AsInteger());
        Assert.IsTrue(seen.Arguments[3].IsNothing, "A number of another unit does not convert.");
        Assert.AreEqual(7, game.Damage);
        var statics = GesBridgeExtensionRegistry.Create(typeof(GameExtensions));
        Assert.IsNotNull(statics.Resolve(new GesExtensionReference("game", "twice", [GesMessageSignature.UnlabeledParameterName])));
        Assert.IsNull(statics.Resolve(new GesExtensionReference("game", "damage", [GesMessageSignature.UnlabeledParameterName])), "Instance methods need an instance.");
    }

    [TestMethod]
    public void RandomGeneratorParametersDrawFromTheHostGenerator()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(ArenaExtensions));
        var (seen, result) = Run(
            "emit Seen(a: :arena.first(count: 2), b: :arena.middle(count: 3, 0.5), c: :arena.spawnSpots(count: 2, margin: 1, spacing: 2), d: :arena.only())",
            registry,
            seed: 42);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        var expected = GesRandomGenerator.FromSeed(42L);
        Assert.AreEqual(ArenaExtensions.Draw(expected, 2, 0), seen!.Arguments[0].AsText(), "The first parameter receives the host generator.");
        Assert.AreEqual(ArenaExtensions.Draw(expected, 3, 0.5), seen.Arguments[1].AsText(), "A middle parameter receives the host generator.");
        Assert.AreEqual(ArenaExtensions.Draw(expected, 2, 3), seen.Arguments[2].AsText(), "The last parameter receives the host generator.");
        Assert.AreEqual(expected.NextInclusiveInteger(1, 1000), seen.Arguments[3].AsInteger(), "A generator alone leaves no script parameter.");
        var (again, _) = Run("emit Seen(a: :arena.first(count: 2), b: :arena.middle(count: 3, 0.5), c: :arena.spawnSpots(count: 2, margin: 1, spacing: 2), d: :arena.only())", registry, seed: 42);
        for (var index = 0; index < 4; index++) Assert.AreEqual(seen.Arguments[index], again!.Arguments[index], "The same seed draws the same numbers.");
    }

    [TestMethod]
    public void RandomGeneratorParametersFollowRandomScopes()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(ArenaExtensions));
        var (seen, result) = Run(
            "emit Seen(a: :arena.first(count: 2), b: random with 7 (:arena.first(count: 2)), c: :arena.first(count: 2), d: nothing)",
            registry,
            seed: 42);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        var outer = GesRandomGenerator.FromSeed(42L);
        Assert.AreEqual(ArenaExtensions.Draw(outer, 2, 0), seen!.Arguments[0].AsText());
        Assert.AreEqual(ArenaExtensions.Draw(GesRandomGenerator.FromSeed(7L), 2, 0), seen.Arguments[1].AsText(), "A seeded scope supplies its stream.");
        Assert.AreEqual(ArenaExtensions.Draw(outer, 2, 0), seen.Arguments[2].AsText(), "The outer stream continues after the scope.");
    }

    [TestMethod]
    public void RandomGeneratorParametersAreNoScriptArguments()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(ArenaExtensions), typeof(WideExtensions));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("arena", "spawnSpots", ["count", "margin", "spacing"])));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("arena", "first", ["count"])));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("arena", "middle", ["count", GesMessageSignature.UnlabeledParameterName])));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("arena", "only", [])));
        Assert.IsNotNull(registry.Resolve(new GesExtensionReference("wide", "four", ["a", "b", "c", "d"])), "The four-parameter limit counts only script parameters.");
        Assert.IsNull(registry.Resolve(new GesExtensionReference("arena", "spawnSpots", ["count", "margin", "spacing", "random"])));
        var (seen, result) = Run(
            "emit Seen(a: :wide.four(a: 1, b: 2, c: 3, d: 4), b: :arena.withCall(1, 2, 3, 4), c: :arena.spawnSpots(count: 1, margin: 1m, spacing: 2), d: :arena.first(count: 'x'))",
            GesBridgeExtensionRegistry.Create(typeof(ArenaExtensions), typeof(WideExtensions)),
            seed: 1);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        Assert.AreEqual(1234L, seen!.Arguments[0].AsInteger(), "Script arguments around the generator keep their order.");
        Assert.IsTrue(seen.Arguments[1].AsBoolean(), "A GesExtensionCall and a generator parameter can be combined.");
        Assert.IsTrue(seen.Arguments[2].IsNothing, "An argument after the generator converts strictly.");
        Assert.IsTrue(seen.Arguments[3].IsNothing);
    }

    [TestMethod]
    public void InvalidRandomGeneratorParametersFailRegistration()
    {
        var two = Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(TwoGeneratorsExtensions)));
        StringAssert.Contains(two.Message, "declares more than one GesRandomGenerator parameter");
        var described = Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(DescribedGeneratorExtensions)));
        StringAssert.Contains(described.Message, "receives the call's random generator and must not declare GesParamAttribute");
        var predicate = Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(RandomPredicateExtensions)));
        StringAssert.Contains(predicate.Message, "requires one parameter and a bool or bool? result");
    }

    [TestMethod]
    public void TheHostNamespaceFailsRegistration()
    {
        var error = Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(HostNamespaceExtensions)));
        StringAssert.Contains(error.Message, "cannot use the namespace 'host'");
        Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(NestedHostNamespaceExtensions)));
    }

    [TestMethod]
    public void NestedNamespacesAreNamespacesOfTheirOwn()
    {
        var registry = GesBridgeExtensionRegistry.Create(typeof(NavigationExtensions), typeof(NestedNavigationExtensions));
        var (seen, result) = Run(
            "emit Seen(a: :navigation.core.half(value: 5), b: 11 is :navigation.core.isFar, c: 150m is :navigation.isFar, d: 9 is :navigation.core.isFar)",
            registry);
        Assert.AreEqual(GesExecutionState.Completed, result.State);
        Assert.AreEqual(2.5, seen!.Arguments[0].AsNumber());
        Assert.IsTrue(seen.Arguments[1].AsBoolean());
        Assert.IsTrue(seen.Arguments[2].AsBoolean());
        Assert.IsFalse(seen.Arguments[3].AsBoolean());
        Assert.IsNull(registry.Resolve(new GesExtensionReference("navigation", "half", ["value"])));
        Assert.ThrowsExactly<ArgumentException>(() => GesBridgeExtensionRegistry.Create(typeof(MalformedNamespaceExtensions)));
    }

    [TestMethod]
    public void RegistriesListTheirMembersAndThoseOfTheirBase()
    {
        static string[] Listed(IGesExtensionRegistry registry) => registry.References!.Select(reference => reference.SignatureId).Order(StringComparer.Ordinal).ToArray();

        var statics = GesBridgeExtensionRegistry.Create(typeof(GameExtensions), typeof(NestedNavigationExtensions));
        CollectionAssert.AreEqual(new[] { "game.twice(_)", "navigation.core.half(value)", "navigation.core.isFar(_)" }, Listed(statics));
        Assert.IsEmpty(GesBridgeExtensionRegistry.Create().References!);
        foreach (var reference in statics.References!) Assert.IsNotNull(statics.Resolve(reference));

        // The instance's `twice` stands in front of that of the base and is listed once.
        var chained = GesBridgeExtensionRegistry.CreateBuilder(statics).AddInstance(new GameExtensions()).Build();
        CollectionAssert.AreEqual(new[] { "game.damage(_)", "game.twice(_)", "navigation.core.half(value)", "navigation.core.isFar(_)" }, Listed(chained));
        CollectionAssert.AreEqual(Listed(chained), Listed(GesHostLibrary.Extensions(GesGeometryLibrary.Extensions(chained))));
        CollectionAssert.AreEqual(Listed(statics), Listed(GesBridgeExtensionRegistry.CreateBuilder(GesGeometryLibrary.Extensions()).Add<GameExtensions>().Add(typeof(NestedNavigationExtensions)).Build()));

        var schemas = GesSchemaSet.Parse(
            "extension :game { function damage(_ amount: :Number integer) → :Number integer }\n"
                + "extension :navigation.core {\n  function half(value: :Number) → :Number\n  predicate isFar(_ value: :Number)\n}");
        CollectionAssert.AreEqual(new[] { "Undeclared game.twice(_)" }, schemas.CheckExtensions(chained).Select(issue => $"{issue.Kind} {issue.Reference.SignatureId}").ToArray());
        Assert.IsEmpty(schemas.CheckExtensions(GesBridgeExtensionRegistry.Create(typeof(NestedNavigationExtensions)), "navigation.core"));
    }

    // A generator the Bridge gives a method is no argument of a call, so neither a declaration nor the check names it; one namespace
    // may come from several blocks and several registries.
    [TestMethod]
    public void TheCheckKnowsNoGeneratorAndJoinsBlocksAndRegistriesOfOneNamespace()
    {
        var arena = GesSchemaSet.Parse("extension :arena {\n  function first(count: :Number integer) → :Text\n  function middle(count: :Number integer, _ offset: :Number) → :Text\n"
            + "  function spawnSpots(count: :Number integer, margin: :Number, spacing: :Number) → :Text\n  function only() → :Number integer\n}\n"
            + "extension :arena { function withCall(_ a: :Number, _ b: :Number, _ c: :Number, _ d: :Number) → :Boolean }");
        var registry = GesBridgeExtensionRegistry.Create(typeof(ArenaExtensions));
        CollectionAssert.AreEqual(Array.Empty<string>(), arena.CheckExtensions(registry).Select(issue => $"{issue.Kind} {issue.Reference.SignatureId}").ToArray());

        var core = GesSchemaSet.Parse(new GesSchemaSource("a.gess", "module engine.a\nextension :navigation.core { function half(value: :Number) → :Number }\nextension :game { function twice(_ value: :Number) → :Number }"),
            new GesSchemaSource("b.gess", "module engine.b\nextension :navigation.core { predicate isFar(_ value: :Number) }\nextension :navigation.core { function third(value: :Number) → :Number }"));
        var joined = GesBridgeExtensionRegistry.CreateBuilder(GesBridgeExtensionRegistry.Create(typeof(NestedNavigationExtensions), typeof(GameExtensions))).Add(typeof(MoreNavigationExtensions)).Build();
        CollectionAssert.AreEqual(Array.Empty<string>(), core.CheckExtensions(joined).Select(issue => $"{issue.Kind} {issue.Reference.SignatureId}").ToArray());
        CollectionAssert.AreEqual(new[] { "Missing navigation.core.third(value)" },
            core.CheckExtensions(GesBridgeExtensionRegistry.Create(typeof(NestedNavigationExtensions)), "navigation.core").Select(issue => $"{issue.Kind} {issue.Reference.SignatureId}").ToArray());
    }

    [GesExtension("navigation.core")]
    private static class MoreNavigationExtensions
    {
        [GesFunction("third")]
        public static double Third([GesParam("value", GesBytecodeTypeKind.Float)] double value) => value / 3;
    }

    [TestMethod]
    public void ARegistryInFrontOfOneThatCannotListCannotListEither()
    {
        IGesExtensionRegistry chained = GesBridgeExtensionRegistry.CreateBuilder(new SilentRegistry()).Add<GameExtensions>().Build();
        Assert.IsNull(chained.References);
        Assert.IsNull(GesHostLibrary.Extensions(chained).References);
        var schemas = GesSchemaSet.Parse("extension :game { function damage(_ amount: :Number integer) → :Number integer }");
        Assert.AreEqual(GesExtensionIssueKind.Missing, schemas.CheckExtensions(chained).Single().Kind, "Only what is missing is found.");
    }

    private sealed class SilentRegistry : IGesExtensionRegistry
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => null;
    }
}
