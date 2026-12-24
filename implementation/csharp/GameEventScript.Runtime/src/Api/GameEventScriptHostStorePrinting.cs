// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    /// <summary>
    /// Prints the entries of handle types the host owns as one store document (specs/HostRuntime.md#printing-stores), which
    /// <see cref="LoadStores"/> reads back: entries in key order, without fields equal to their default or computed fields.
    /// </summary>
    /// <param name="types">
    /// The handle type names without <c>@</c>, in section order; <see langword="null"/> prints the types the host's own storage
    /// keeps in code-point order of the names, <c>@Conflict</c> only while it holds parked conflicts. Types with a native
    /// source, read-only or writable, and lease types are printed only by naming them.
    /// </param>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>. <see cref="GesDocumentFormat.Blocks"/>
    /// writes the records of state schemas with a block form as blocks.</param>
    /// <returns>The store document, or an empty text when no type is printed.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="types"/> holds <see langword="null"/>, a name twice or a type the host does not own: an unknown type,
    /// a cache, <c>@Transaction</c> or an internal type no loaded Program declares.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The host is executing a callback, pumping, or has a paused script handler.
    /// </exception>
    public string PrintStores(IReadOnlyList<string>? types = null, GesDocumentFormat? format = null)
    {
        var names = PrintedNames(types, staged: false);
        RequireStoreAccess("print stores");
        return PrintNamedStores(names, format, staged: false);
    }

    // Prints the host's own storage as the running transaction will leave it, for its commit writer.
    internal string PrintCommitStores(IReadOnlyList<string>? types, GesDocumentFormat? format)
        => PrintNamedStores(PrintedNames(types, staged: true), format, staged: true);

    // The printed type names in section order: the given ones, or those of the host's own storage in code-point order; staged
    // counts the parked conflicts as the running transaction will leave them.
    private List<string> PrintedNames(IReadOnlyList<string>? types, bool staged)
    {
        List<string> names;
        if (types is null)
        {
            names = [];
            foreach (var store in Storage.Stores)
            {
                // Only the host's own storage: a load of it and a native source together would write several sources. `@Conflict`
                // always exists, but is printed by default only while it holds parked conflicts.
                if (store.Source is not null) continue;
                if (ReferenceEquals(store, Storage.Conflicts) && (staged ? Storage.StagedCount(store) : store.Count) == 0) continue;
                if (PrintedFields(store.Type.Name) is not null) names.Add(store.Type.Name);
            }
            names.Sort(GesText.CompareScalarOrdinal);
        }
        else
        {
            names = new List<string>(types.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in types)
            {
                if (name is null) throw new ArgumentException("A type name is null.", nameof(types));
                if (!seen.Add(name)) throw new ArgumentException($"The type name {name} is given twice.", nameof(types));
                names.Add(name);
            }
        }

        return names;
    }

    // Prints committed stores, or with staged those of the host's own storage as the running transaction will leave them.
    private string PrintNamedStores(List<string> names, GesDocumentFormat? format, bool staged)
    {
        var stores = new List<(string, GesResolvedDeclaration?, List<(string, GesValue)>)>(names.Count);
        foreach (var name in names)
        {
            var written = PrintedFields(name) ?? throw new ArgumentException($"The host does not own the handle type @{name}.", "types");
            var store = Storage.Store(name)!;
            if (staged && store.Source is not null) throw new ArgumentException($"The host's own storage does not keep the handle type @{name}.", "types");
            // A type with a state schema writes bare names where its fields read them (specs/Documents.md#type-directed-names).
            var type = HandleResolvers[name].Type;
            var state = type.IsInternal ? null : type.Resolved?.State;
            stores.Add((name, state, PrintedEntries(store, written, staged)));
        }

        return GesDocumentFormatter.PrintStores(stores, format ?? new GesDocumentFormat());
    }

    // Whether each field of an owned store is written, in its canonical field order: an internal type writes its
    // constructor's arguments, so never a computed field. Null when the host does not own the type.
    private bool[]? PrintedFields(string name)
    {
        if (!HandleResolvers.TryGetValue(name, out var binding) || ReferenceEquals(binding.Type, GesHandleType.Transaction)) return null;
        if (Storage.Store(name) is not { } store) return null;
        var written = new bool[store.FieldCount];
        // Parked conflicts have no constructor; a document writes all their fields.
        if (!binding.Type.IsInternal || ReferenceEquals(binding.Type, GesHandleType.Conflict))
        {
            Array.Fill(written, true);
            return written;
        }

        if (StateConstructor(binding.Type) is not { } declared) return null;
        var (program, constructor) = declared;
        foreach (var argument in constructor.ArgumentNames)
        {
            var argumentName = program.FetchString(argument);
            for (var field = 0; field < written.Length; field++)
                if (store.FieldName(field) == argumentName) written[field] = true;
        }

        return written;
    }

    // The entries of a store in key order, each its key text and the Map of its written fields that differ from their
    // defaults. A native source lists and resolves its entries as it reads between reports, a read-only one only after
    // its first applied report; an entry it does not list or answers not visible for is left out.
    private List<(string, GesValue)> PrintedEntries(GesInternalStore store, bool[] written, bool staged)
    {
        var entries = new List<(string, GesValue)>();
        var fields = new GesValue[store.FieldCount];
        if (store.Source is null)
        {
            // The entries of the running transaction replace the committed ones in the same key order.
            var changed = staged ? Storage.StagedEntries(store) : [];
            var next = 0;
            for (var slot = 0; slot < store.Count; slot++)
            {
                var key = store.Key(slot);
                var order = 1;
                while (next < changed.Count && (order = changed[next].Key.CompareTo(key)) <= 0)
                {
                    AddStaged(changed[next++]);
                    if (order == 0) break;
                }

                if (order == 0) continue;
                for (var field = 0; field < fields.Length; field++) fields[field] = store.Field(slot, field);
                entries.Add((GesStore.KeyText(key), GesStore.PrintedRecord(store, written, fields)));
            }

            while (next < changed.Count) AddStaged(changed[next++]);
            return entries;

            void AddStaged((GesHandle Key, GesValue[]? Fields) entry)
            {
                if (entry.Fields is null) return;
                Array.Copy(entry.Fields, fields, fields.Length);
                entries.Add((GesStore.KeyText(entry.Key), GesStore.PrintedRecord(store, written, fields)));
            }
        }

        if (store.ReadOnly && !store.Reported) return entries;
        var binding = HandleResolvers[store.Type.Name];
        if (GesHandleStates.Handles(binding, null) is not { } listed) return entries;
        var handles = new List<GesHandle>(listed);
        handles.Sort(static (left, right) => left.CompareTo(right));
        var call = new GesHandleResolveCall();
        foreach (var handle in handles)
        {
            var state = GesHandleStates.Resolve(binding, call, handle, null, 0, ModelChecks);
            if (state.NotVisible) continue;
            store.ReadState(state.State, fields);
            entries.Add((GesStore.KeyText(handle), GesStore.PrintedRecord(store, written, fields)));
        }

        return entries;
    }
}
