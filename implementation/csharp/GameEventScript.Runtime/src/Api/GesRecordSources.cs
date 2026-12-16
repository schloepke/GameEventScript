// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// How the runtime reads one field of a lazy Record (specs/PublicApi.md#lazy-records). The kind decides when the field is
/// read and whether its value is kept; it never changes what scripts and APIs observe.
/// </summary>
public enum GesRecordFieldKind : byte
{
    /// <summary>
    /// Never a List, Map, Record, Message or handle, and cheap to read: read on every access and never kept, such as a
    /// Number, Quantity, Boolean or a value the source already holds.
    /// </summary>
    Plain = 0,

    /// <summary>
    /// Never a List, Map, Record, Message or handle, but reading it may allocate, such as Text or a Point the source
    /// builds: read on first access and kept for every later one.
    /// </summary>
    Cached = 1,

    /// <summary>
    /// A handle or absent: read once when the Record is created, so the Record knows whether it holds a handle, and on
    /// every access.
    /// </summary>
    Handle = 2,

    /// <summary>
    /// Any value, such as a List, Map or another Record: read and kept when the Record is created, so its nesting depth
    /// and the handles it holds count like those of an eager Record.
    /// </summary>
    Nested = 3,
}

/// <summary>
/// The type name and the declared fields of the lazy Records of one type, checked and ordered once and shared by all
/// sources of that type (specs/PublicApi.md#lazy-records). Immutable.
/// </summary>
public sealed class GesRecordShape
{
    private readonly Dictionary<string, int> _indexes;

    /// <summary>
    /// Creates the shape of a Record type from its fields in declared order.
    /// </summary>
    /// <param name="typeName">The Record type name, as for an eager Record.</param>
    /// <param name="fieldNames">The field names in declared order; each unique and valid Unicode.</param>
    /// <param name="fieldKinds">The kind of each field, paired by position with <paramref name="fieldNames"/>.</param>
    /// <exception cref="ArgumentNullException">An argument or a field name is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A name is not valid Unicode, a field name repeats, a kind is undefined or the
    /// lists differ in length.</exception>
    public GesRecordShape(string typeName, IReadOnlyList<string> fieldNames, IReadOnlyList<GesRecordFieldKind> fieldKinds)
    {
        _ = typeName ?? throw new ArgumentNullException(nameof(typeName));
        _ = fieldNames ?? throw new ArgumentNullException(nameof(fieldNames));
        _ = fieldKinds ?? throw new ArgumentNullException(nameof(fieldKinds));
        GameEventScript.Syntax.GesText.RequireValidUnicode(typeName, nameof(typeName));
        if (fieldNames.Count != fieldKinds.Count) throw new ArgumentException("Every field needs one kind.", nameof(fieldKinds));
        var count = fieldNames.Count;
        var names = new string[count];
        var kinds = new GesRecordFieldKind[count];
        _indexes = new Dictionary<string, int>(count, StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            var name = fieldNames[index] ?? throw new ArgumentNullException(nameof(fieldNames));
            GameEventScript.Syntax.GesText.RequireValidUnicode(name, nameof(fieldNames));
            if (!_indexes.TryAdd(name, index)) throw new ArgumentException($"The field '{name}' is declared more than once.", nameof(fieldNames));
            var kind = fieldKinds[index];
            if (kind > GesRecordFieldKind.Nested) throw new ArgumentException("A field kind is undefined.", nameof(fieldKinds));
            names[index] = name;
            kinds[index] = kind;
            if (kind is GesRecordFieldKind.Handle or GesRecordFieldKind.Nested) ReadsAtCreation = true;
        }

        TypeName = typeName;
        Names = names;
        Kinds = kinds;
        FieldNames = GesReadOnlyArray<string>.FromOwnedArray(names);
        FieldKinds = GesReadOnlyArray<GesRecordFieldKind>.FromOwnedArray(kinds);
        // The canonical order of the materialized map: field names by Unicode scalars.
        CanonicalOrder = new int[count];
        CanonicalNames = new string[count];
        for (var index = 0; index < count; index++) CanonicalOrder[index] = index;
        var sorted = (string[])names.Clone();
        Array.Sort(sorted, CanonicalOrder, GameEventScript.Syntax.GesText.ScalarComparer);
        Array.Copy(sorted, CanonicalNames, count);
    }

    /// <summary>Gets the Record type name.</summary>
    public string TypeName { get; }

    /// <summary>Gets the field names in declared order.</summary>
    public IReadOnlyList<string> FieldNames { get; }

    /// <summary>Gets the kind of each field in declared order.</summary>
    public IReadOnlyList<GesRecordFieldKind> FieldKinds { get; }

    /// <summary>Gets the number of declared fields.</summary>
    public int FieldCount => Names.Length;

    /// <summary>
    /// Returns the declared index of a field.
    /// </summary>
    /// <param name="fieldName">The field name.</param>
    /// <returns>The index, or -1 when the shape declares no such field.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="fieldName"/> is <see langword="null"/>.</exception>
    public int IndexOf(string fieldName)
        => _indexes.TryGetValue(fieldName ?? throw new ArgumentNullException(nameof(fieldName)), out var index) ? index : -1;

    internal string[] Names { get; }
    internal GesRecordFieldKind[] Kinds { get; }
    // Declared indexes in canonical (scalar-sorted) name order, and the names in that order, shared by every full map.
    internal int[] CanonicalOrder { get; }
    internal string[] CanonicalNames { get; }
    // Whether a field is read when a Record is created.
    internal bool ReadsAtCreation { get; }
}

/// <summary>
/// The immutable fields of one lazy Record (specs/PublicApi.md#lazy-records), which <see cref="GesValue.GesRecord(IGesRecordSource)"/>
/// turns into a Record value whose fields are read on demand. Scripts and APIs see an ordinary Record of the same fields;
/// a field read reads one field, and a use of the whole Record (equality, text, JSON, iteration, storing) builds the full
/// map once.
/// </summary>
/// <remarks>
/// A source must be an immutable snapshot: <see cref="Field"/> must give the same value for the same index on every call,
/// from any thread, must not fail and must agree with <see cref="Shape"/> and <see cref="PresentFieldCount"/>. Never wrap
/// a mutable model object; copy what the Record shows when the source is created. The runtime trusts the source, as it
/// trusts the values given to an eager Record; building the full map of a source that breaks this contract throws an
/// <see cref="InvalidOperationException"/>.
/// </remarks>
public interface IGesRecordSource
{
    /// <summary>Gets the shape of the Record, shared by all sources of its type.</summary>
    GesRecordShape Shape { get; }

    /// <summary>Gets the number of present fields, that is those for which <see cref="Field"/> gives a value other than Nothing.</summary>
    int PresentFieldCount { get; }

    /// <summary>
    /// Reads one field.
    /// </summary>
    /// <param name="index">The declared index of the field in <see cref="Shape"/>.</param>
    /// <returns>The field value, or Nothing when the field is absent, which a full map leaves out: a lazy Record has no field
    /// that holds Nothing.</returns>
    GesValue Field(int index);
}
