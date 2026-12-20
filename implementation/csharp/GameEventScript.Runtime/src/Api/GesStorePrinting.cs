// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

public sealed partial class GesStore
{
    // The position of a created entry, which no document declares.
    private static readonly GesSourceLocation CreatedOrigin = new("", ModuleName: "");

    /// <summary>
    /// Creates a store of a handle type from its entries (specs/Documents.md#creating-and-printing-stores), as a native source or a database holds
    /// them: each a handle and its state, checked against the state schema like a resolver's answer. The store holds the entries as
    /// <see cref="Read(GesHandleType, IReadOnlyList{GesStoreRoot}, IGesStoreFiles, IReadOnlyList{GesStore})"/> would read them and prints
    /// them with <see cref="Print(GesDocumentFormat)"/> without a host.
    /// </summary>
    /// <param name="type">The handle type, which has a state and is not internal.</param>
    /// <param name="entries">
    /// The entries in any order: each handle of the type, without projection or ref, whose version is not kept, and its state, a Record of
    /// the state type.
    /// </param>
    /// <returns>
    /// The store: entries sorted by id with their states, defaults applied, their handles without version, or with the content hash
    /// of their state for a type <c>versioned by hash(#ges)</c>, and an origin without root, path or position.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/>, <paramref name="entries"/> or a handle is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The type has no state or is internal, a handle is no handle of the type or carries a projection or ref, two handles have the same
    /// identity, or a state does not fit the state schema.
    /// </exception>
    public static GesStore Create(GesHandleType type, IEnumerable<(GesHandle Handle, GesValue State)> entries)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        if (!type.HasState) throw new ArgumentException($"@{type.Name} has no state; a store needs a type with one.", nameof(type));
        if (type.IsInternal) throw new ArgumentException($"@{type.Name} is internal; only its host keeps its entries.", nameof(type));
        var created = new List<GesStoreEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var hashed = Hashed(type);
        foreach (var (handle, state) in entries)
        {
            if (handle is null) throw new ArgumentNullException(nameof(entries));
            if (!Fits(type, handle) || IdOf(type, handle) is not { } id)
                throw new ArgumentException($"{handle} is no handle of @{type.Name}.", nameof(entries));
            if (handle.Projection.Length > 0 || !handle.Ref.IsNothing)
                throw new ArgumentException($"{handle} carries a projection or a ref.", nameof(entries));
            if (!ids.Add(id)) throw new ArgumentException($"Two entries are {handle.WithoutVersion()}.", nameof(entries));
            if (GesHandleStates.Normalized(type, state) is not { } normalized)
                throw new ArgumentException($"The state of {handle.WithoutVersion()} does not fit :{type.StateName}.", nameof(entries));
            var identity = handle.WithView(default, "");
            if (hashed)
            {
                var bytes = new byte[GesHash32.Length];
                GesSchemaValues.ContentHash(type, normalized).CopyTo(bytes);
                identity = identity.WithVersion(GesValue.GesBytes(bytes));
            }

            created.Add(new GesStoreEntry(id, identity, normalized, CreatedOrigin));
        }

        created.Sort(static (left, right) => GesText.CompareScalarOrdinal(left.Id, right.Id));
        return new GesStore(type, created.ToArray(), []);
    }

    /// <summary>
    /// Prints the store as a store document of its type (specs/HostRuntime.md#printing-stores), exactly as a host that owns the
    /// entries prints them with <see cref="GameEventScriptHost.PrintStores"/>: entries in key order, without fields equal to their
    /// default or computed fields, nested records as Maps.
    /// </summary>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>.</param>
    /// <returns>The store document, which <see cref="Read(GesHandleType, IReadOnlyList{GesStoreRoot}, IGesStoreFiles, IReadOnlyList{GesStore})"/> reads back to the same entries.</returns>
    /// <exception cref="InvalidOperationException">The store is a network cache.</exception>
    public string Print(GesDocumentFormat? format = null)
    {
        if (View is not null) throw new InvalidOperationException($"The store of @{Type.Name} is a network cache.");
        return GesDocumentFormatter.PrintStores([Printed()], format ?? new GesDocumentFormat());
    }

    /// <summary>
    /// Prints stores of several handle types as one store document (specs/HostRuntime.md#printing-stores), as a host prints the
    /// types it owns: the header names every type in the given order, a single type writes its entries at the root, several types
    /// one section each, and a type without entries none.
    /// </summary>
    /// <param name="stores">The stores, of distinct types, in header and section order.</param>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>.</param>
    /// <returns>The store document, or an empty text for no store.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stores"/> or a store is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two stores share a type, or a store is a network cache.</exception>
    public static string Print(IReadOnlyList<GesStore> stores, GesDocumentFormat? format = null)
    {
        if (stores is null) throw new ArgumentNullException(nameof(stores));
        var printed = new List<(string, GesResolvedDeclaration?, List<(string, GesValue)>)>(stores.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var store in stores)
        {
            if (store is null) throw new ArgumentNullException(nameof(stores));
            if (!names.Add(store.Type.Name)) throw new ArgumentException($"More than one store of @{store.Type.Name}.", nameof(stores));
            if (store.View is not null) throw new ArgumentException($"The store of @{store.Type.Name} is a network cache.", nameof(stores));
            printed.Add(store.Printed());
        }

        return GesDocumentFormatter.PrintStores(printed, format ?? new GesDocumentFormat());
    }

    // The type name, state schema and printed entries of the store, in key order, as the host prints an owned external type.
    private (string, GesResolvedDeclaration?, List<(string, GesValue)>) Printed()
    {
        var shape = new GesInternalStore(Type, null, true);
        var written = new bool[shape.FieldCount];
        Array.Fill(written, true);
        var ordered = (GesStoreEntry[])_entries.Clone();
        Array.Sort(ordered, static (left, right) => left.Handle.CompareTo(right.Handle));
        var fields = new GesValue[shape.FieldCount];
        var entries = new List<(string, GesValue)>(ordered.Length);
        foreach (var entry in ordered)
        {
            shape.ReadState(entry.Value, fields);
            entries.Add((KeyText(entry.Handle), PrintedRecord(shape, written, fields)));
        }

        return (Type.Name, Type.Resolved.State, entries);
    }

    // Whether a handle has the type's form: its name, a part exactly when the type has one, and an id and part a store document
    // could declare (specs/Documents.md#ids).
    internal static bool Fits(GesHandleType type, GesHandle handle)
    {
        if (handle.TypeName != type.Name || handle.HasPart != (type.Part is not null)) return false;
        var id = type.Part is null ? type.Id : type.Root?.Id;
        if (id is { } form && !KeyFits(form, handle.Id)) return false;
        return type.Part is not { } part || KeyFits(part, handle.Part);
    }

    // Whether a key value lies in its form: a Text of at most its UTF-8 bytes, or an integer Number in its range.
    private static bool KeyFits(GesHandleKey form, GesValue value)
    {
        if (form.IsText) return value.ValueKind == GesBytecodeTypeKind.Text && Encoding.UTF8.GetByteCount(value.AsText()) <= form.MaxLength;
        return value.ValueKind == GesBytecodeTypeKind.Integer && value.AsInteger() >= form.Minimum && value.AsInteger() <= form.Maximum;
    }

    // The Map of the written fields that hold a value other than their default; shared with the host's printing.
    internal static GesValue PrintedRecord(GesInternalStore store, bool[] written, GesValue[] fields)
    {
        var defaults = store.Defaults;
        var keys = new List<string>();
        var values = new List<GesValue>();
        for (var field = 0; field < fields.Length; field++)
        {
            if (!written[field] || fields[field].IsNothing) continue;
            if (store.HasDefaults && fields[field].EqualsValue(in defaults[field])) continue;
            keys.Add(store.FieldName(field));
            values.Add(fields[field]);
        }

        return GesValue.GesMap(keys.ToArray(), values.ToArray());
    }

    // An entry's key as a store document writes it: the handle's text without type and version.
    internal static string KeyText(GesHandle handle)
    {
        var text = handle.WithoutVersion().ToString();
        return text.Substring(handle.TypeName.Length + 2);
    }
}
