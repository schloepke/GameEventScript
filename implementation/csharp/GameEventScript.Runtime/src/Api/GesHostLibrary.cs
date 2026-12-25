// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// The standard host library (specs/Language.md#standard-host-library): the extension functions <c>:host.storage()</c> with its
/// result type <c>:HostStorage</c> and <c>:host.now()</c>, which let scripts read what their host holds and the time of its wall clock. A host that offers it passes
/// <see cref="Catalog"/> to the compiler and <see cref="Extensions"/> to the host, each in front of its own catalog or
/// registry. The namespace <c>host</c> belongs to GES: without the library a call of it is a compile error, and the
/// library never hands a <c>host</c> call to the registry behind it.
/// </summary>
/// <remarks>
/// <c>:host.storage()</c> returns <c>:HostStorage(free: f, bytes: b, limit: l)</c> as Number fields that hold exact integer logical bytes of the host's own
/// storage (specs/HostRuntime.md#storage), read once per call: <c>bytes</c> is what it holds, <c>limit</c> the storage limit
/// and <c>free</c> is <c>limit - bytes</c>, never below 0. Without a limit, <c>limit</c> and <c>free</c> are <c>nothing</c>.
/// Entries of native sources are not the host's storage and do not count.
/// <para>
/// <c>:host.now()</c> returns an <c>:Instant</c> of the host's wall clock (<see cref="GesHostBuilder.WithWallClock"/>), which the host
/// reads once per logical message, at the first call, so that every handler of the message and every call in it sees the same instant
/// (specs/HostRuntime.md#wall-clock). A reading outside the years 0001 to 9999 is <c>nothing</c>.
/// </para>
/// </remarks>
public static class GesHostLibrary
{
    /// <summary>The extension namespace of the functions. It and every namespace below it, such as <c>host.time</c>, belong to GES.</summary>
    public const string Namespace = "host";

    private static readonly GesExternalTypeDefinition StorageDefinition = new(
        "HostStorage",
        [new GesExternalTypeFieldDefinition("free", GesBytecodeTypeKind.Float), new GesExternalTypeFieldDefinition("bytes", GesBytecodeTypeKind.Float),
         new GesExternalTypeFieldDefinition("limit", GesBytecodeTypeKind.Float)],
        []);

    /// <summary>Gets the declaration of <c>:HostStorage</c>.</summary>
    public static IReadOnlyList<GesExternalTypeDefinition> Types { get; } = new[] { StorageDefinition };

    /// <summary>Creates the compiler catalog of the library in front of another one.</summary>
    /// <param name="next">The catalog that resolves every other type, or null for none.</param>
    /// <returns>The catalog.</returns>
    public static IGesExternalTypeCatalog Catalog(IGesExternalTypeCatalog? next = null) => new CatalogOverlay(next);

    /// <summary>Creates the host registry of the library's functions in front of another one.</summary>
    /// <param name="next">The registry that resolves every other extension, or null for none.</param>
    /// <returns>The registry.</returns>
    public static IGesExtensionRegistry Extensions(IGesExtensionRegistry? next = null) => new ExtensionOverlay(next);

    /// <summary>Whether a compiler catalog offers the library, so that scripts may call <c>:host</c>.</summary>
    internal static bool IsOffered(IGesExternalTypeCatalog catalog) => ReferenceEquals(catalog.Resolve("HostStorage"), StorageDefinition);

    /// <summary>Whether an extension namespace belongs to GES: <c>host</c> and every one below it.</summary>
    internal static bool Owns(string extensionName) => extensionName == Namespace || extensionName.StartsWith(Namespace + ".", StringComparison.Ordinal);

    /// <summary>Whether the library has a function of this namespace, name and argument count.</summary>
    internal static bool HasFunction(string extensionName, string name, int argumentCount)
        => extensionName == Namespace && name is "storage" or "now" && argumentCount == 0;

    private sealed class CatalogOverlay(IGesExternalTypeCatalog? next) : IGesExternalTypeCatalog
    {
        private readonly List<GesExternalTypeDefinition> _types = Merge(next);

        public IReadOnlyList<GesExternalTypeDefinition> Types => _types;

        public GesExternalTypeDefinition? Resolve(string typeName) => typeName == "HostStorage" ? StorageDefinition : next?.Resolve(typeName);

        private static List<GesExternalTypeDefinition> Merge(IGesExternalTypeCatalog? next)
        {
            var types = new List<GesExternalTypeDefinition> { StorageDefinition };
            if (next is not null)
                foreach (var type in next.Types)
                    if (type.Name != "HostStorage") types.Add(type);
            return types;
        }
    }

    private sealed class ExtensionOverlay(IGesExtensionRegistry? next) : IGesExtensionRegistry
    {
        private static readonly StorageFunction Storage = new();
        private static readonly NowFunction Now = new();

        // Those of the registry behind it outside the namespaces of GES, which it is never asked for.
        public IReadOnlyList<GesExtensionReference>? References => GesExtensionReference.ListBehind(next, reference => Owns(reference.ExtensionName));

        public IGesExtensionFunction? Resolve(GesExtensionReference reference)
        {
            if (reference is null) throw new ArgumentNullException(nameof(reference));
            if (!Owns(reference.ExtensionName)) return next?.Resolve(reference);
            return reference.SignatureId switch
            {
                "host.storage()" => Storage,
                "host.now()" => Now,
                _ => null
            };
        }
    }

    private sealed class StorageFunction : IGesExtensionFunction
    {
        public void Invoke(GesExtensionCall call)
        {
            var storage = call.Context.Storage;
            call.SetValue(GesValue.GesExternal(new StorageValue(storage.Bytes, storage.Limit)));
        }
    }

    private sealed class NowFunction : IGesExtensionFunction
    {
        public void Invoke(GesExtensionCall call) => call.SetValue(GesValue.TemporalOrNothing(GesBytecodeTypeKind.Instant, call.Context.WallMilliseconds));
    }

    /// <summary>A <c>:HostStorage</c> read by one call.</summary>
    private sealed class StorageValue(long bytes, long limit) : IGesExternalValue
    {
        public GesExternalTypeDefinition Definition => StorageDefinition;

        public GesValue? GetField(string fieldName) => fieldName switch
        {
            "bytes" => GesValue.GesInteger(bytes),
            "limit" => limit > 0 ? GesValue.GesInteger(limit) : GesValue.GesNothing(),
            "free" => limit > 0 ? GesValue.GesInteger(Math.Max(0, limit - bytes)) : GesValue.GesNothing(),
            _ => null
        };
    }
}
