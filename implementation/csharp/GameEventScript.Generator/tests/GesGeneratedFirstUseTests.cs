// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Runtime.Loader;
using GameEventScript.Api;

namespace GameEventScript.Tests.Generator;

// The lazily created statics of generated C# code, which several threads may use for the first time at once: every thread
// must get the one object that stays, because schemas of two sets are different schemas even when their sources are equal.
[TestClass]
public sealed class GesGeneratedFirstUseTests
{
    private const int Threads = 4;
    private const int Rounds = 25;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // A second copy of this assembly has statics of its own, so resetting them disturbs no other test.
    private sealed class Copy() : AssemblyLoadContext("first-use", isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) => null;
    }

    [TestMethod]
    public void ThreadsThatUseAGeneratedStaticFirstGetTheSameObject()
    {
        var context = new Copy();
        try
        {
            var types = context.LoadFromAssemblyPath(typeof(GesGeneratedFirstUseTests).Assembly.Location).GetTypes()
                .Where(type => type.Namespace?.StartsWith("GameEventScript.Tests.Generator", StringComparison.Ordinal) == true).ToArray();
            var fields = types.Where(type => !type.ContainsGenericParameters).SelectMany(type => type.GetFields(Statics)).Where(IsLazy).ToArray();
            var readers = fields.Select(field => field.DeclaringType!).Distinct().SelectMany(Readers).ToArray();
            Assert.IsGreaterThan(20, readers.Count(reader => reader.Method.ReturnType == typeof(GesSchemaSet)));
            Assert.IsTrue(readers.Any(reader => reader.Method.ReturnType == typeof(GesSchema)));

            var different = new SortedSet<string>(StringComparer.Ordinal);
            var results = new object?[Threads];
            var current = readers[0];
            using var start = new Barrier(Threads + 1);
            using var end = new Barrier(Threads + 1);
            var stop = false;
            var threads = Enumerable.Range(0, Threads).Select(index => new Thread(() =>
            {
                while (true)
                {
                    start.SignalAndWait();
                    if (stop) return;
                    try { results[index] = current(); }
                    catch (Exception exception) { results[index] = exception; }
                    end.SignalAndWait();
                }
            })
            { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var reader in readers)
            {
                current = reader;
                for (var round = 0; round < Rounds; round++)
                {
                    foreach (var field in fields) field.SetValue(null, null);
                    start.SignalAndWait();
                    end.SignalAndWait();
                    var kept = reader();
                    if (results.Any(result => !ReferenceEquals(result, kept))) different.Add($"{reader.Method.DeclaringType!.FullName}.{reader.Method.Name}");
                }
            }

            stop = true;
            start.SignalAndWait();
            foreach (var thread in threads) thread.Join();
            Assert.IsEmpty(different, string.Join(Environment.NewLine, different));
        }
        finally
        {
            context.Unload();
        }
    }

    // The plain `??=` publishes what a thread created even when another thread has already handed out its own object.
    [TestMethod]
    public void NoGeneratedStaticIsAssignedWithoutAnExchange()
    {
        var directory = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var lines = Directory.GetFiles(directory, "*.g.cs").SelectMany(File.ReadLines).Where(line => line.Contains("??=", StringComparison.Ordinal))
            .Select(line => line.Trim()).Distinct()
            .Where(line => line is not "var lists = __SharingLists ??= new HashSet<object>();" && !line.StartsWith("(keys ??= ", StringComparison.Ordinal)).ToArray();
        Assert.IsEmpty(lines, string.Join(Environment.NewLine, lines));
    }

    private static bool IsLazy(FieldInfo field)
        => !field.IsInitOnly && !field.IsLiteral && field.Name.StartsWith("__", StringComparison.Ordinal) && !field.IsDefined(typeof(ThreadStaticAttribute))
            && !field.FieldType.IsValueType;

    // The static properties of a type that give one of its lazy fields.
    private static IEnumerable<Func<object?>> Readers(Type type)
        => type.GetProperties(Statics).Where(property => property.GetIndexParameters().Length == 0
                && type.GetFields(Statics).Any(field => IsLazy(field) && field.FieldType == property.PropertyType))
            .Select(property => property.GetMethod!.CreateDelegate<Func<object?>>());
}
