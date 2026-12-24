// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// An immutable handle: the identity of an object that lives outside the host, of one handle type, and optionally its
/// version or a ref that names one, and the projection it reads through. Equality, hashing, order and the text form use the
/// type and the identity and ignore version, ref and projection. A handle of a type with a root carries the root's id
/// and its part, if the type has one; an attached handle carries its root's version, a keyed handle its own.
/// </summary>
public sealed class GesHandle : IEquatable<GesHandle>, IComparable<GesHandle>
{
    private GesHandle(string typeName, GesValue id, GesValue version, GesValue reference, GesValue part, bool isKeyed, string projection = "")
    {
        Projection = projection;
        TypeName = typeName;
        Id = id;
        Version = version;
        Ref = reference;
        Part = part;
        IsKeyed = isKeyed && !part.IsNothing;
    }

    /// <summary>Gets the handle type name, without the leading <c>@</c>.</summary>
    public string TypeName { get; }

    /// <summary>Gets the id, an integer Number or a Text; that of a handle of a type with a root is its root's.</summary>
    public GesValue Id { get; }

    /// <summary>
    /// Gets the version: an integer Number for a revision, Bytes for a hash, otherwise Nothing; an attached handle's is its
    /// root's, a keyed handle's its own.
    /// </summary>
    public GesValue Version { get; }

    /// <summary>Gets the ref that names a version through the owner, a Tag or a Text, otherwise Nothing.</summary>
    public GesValue Ref { get; }

    /// <summary>Gets the part of a handle of a type with a root and a part, an integer Number or a Text; Nothing for any other handle.</summary>
    public GesValue Part { get; }

    /// <summary>Gets whether the handle carries a part.</summary>
    public bool HasPart => !Part.IsNothing;

    /// <summary>
    /// Gets whether the handle is a keyed handle with a part, whose text form writes its own version after the part; equality and
    /// order ignore it. A text form with a part but without a version or ref reads as not keyed; a keyed handle that gains a version
    /// is created with <see cref="CreateKeyed"/>.
    /// </summary>
    public bool IsKeyed { get; }

    /// <summary>
    /// Gets the name of the <see href="https://gameeventscript.org/docs/reference/schemas/#projections">projection</see> the
    /// handle reads its state through, without the leading <c>:</c>; empty for the full view.
    /// </summary>
    public string Projection { get; }

    /// <summary>Gets whether the handle carries a version.</summary>
    public bool HasVersion => !Version.IsNothing;

    /// <summary>Creates a handle without a version.</summary>
    /// <param name="typeName">The handle type name, without the leading <c>@</c>.</param>
    /// <param name="id">The id, an integer Number or a Text.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentException">Thrown when the type name or the id is invalid.</exception>
    public static GesHandle Create(string typeName, GesValue id) => new(CheckTypeName(typeName), CheckKey(id, nameof(id)), default, default, default, false);

    /// <summary>Creates a handle with a version.</summary>
    /// <param name="typeName">The handle type name, without the leading <c>@</c>.</param>
    /// <param name="id">The id, an integer Number or a Text.</param>
    /// <param name="version">An integer Number for a revision or 20 or 32 Bytes for a hash; Nothing for none.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentException">Thrown when the type name, the id or the version is invalid.</exception>
    public static GesHandle Create(string typeName, GesValue id, GesValue version)
        => new(CheckTypeName(typeName), CheckKey(id, nameof(id)), CheckVersion(version, nameof(version)), default, default, false);

    /// <summary>
    /// Creates an attached handle (specs/Schemas.md#handles): an object that belongs to the object of a root handle, with the
    /// root's id, version and ref and optionally a part.
    /// </summary>
    /// <param name="typeName">The attached handle type name, without the leading <c>@</c>.</param>
    /// <param name="root">The root handle, which carries no part.</param>
    /// <param name="part">The part, an integer Number or a Text; Nothing for a type without a part.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="root"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the type name or the part is invalid or the root carries a part.</exception>
    public static GesHandle CreateAttached(string typeName, GesHandle root, GesValue part = default)
    {
        if (root is null) throw new ArgumentNullException(nameof(root));
        if (root.HasPart) throw new ArgumentException("A root carries no part.", nameof(root));
        return new GesHandle(CheckTypeName(typeName), root.Id, root.Version, root.Ref, part.IsNothing ? default : CheckKey(part, nameof(part)), false);
    }

    /// <summary>
    /// Creates a keyed handle (specs/Schemas.md#handles): an object of its own, identified by a root handle's id and optionally a
    /// part, with its own version; the root's version and ref are not carried.
    /// </summary>
    /// <param name="typeName">The keyed handle type name, without the leading <c>@</c>.</param>
    /// <param name="root">The root handle, which carries no part.</param>
    /// <param name="part">The part, an integer Number or a Text; Nothing for a type without a part.</param>
    /// <param name="version">An integer Number for a revision or 20 or 32 Bytes for a hash; Nothing for none.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="root"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the type name, the part or the version is invalid or the root carries a part.</exception>
    public static GesHandle CreateKeyed(string typeName, GesHandle root, GesValue part = default, GesValue version = default)
    {
        if (root is null) throw new ArgumentNullException(nameof(root));
        if (root.HasPart) throw new ArgumentException("A root carries no part.", nameof(root));
        return new GesHandle(CheckTypeName(typeName), root.Id, CheckVersion(version, nameof(version)), default, part.IsNothing ? default : CheckKey(part, nameof(part)), true);
    }

    /// <summary>Returns the handle with a version instead of its version or ref; an attached handle takes it as its root's.</summary>
    /// <param name="version">An integer Number for a revision or 20 or 32 Bytes for a hash; Nothing for none.</param>
    /// <returns>The handle with the version.</returns>
    /// <exception cref="ArgumentException">Thrown when the version is invalid.</exception>
    public GesHandle WithVersion(GesValue version) => Derived(new(TypeName, Id, CheckVersion(version, nameof(version)), default, Part, IsKeyed, Projection));

    /// <summary>Returns the handle reading its state through a projection, or through the full view for an empty name.</summary>
    /// <param name="projection">The projection's schema name without the leading <c>:</c>, or empty for the full view.</param>
    /// <returns>The handle with the projection; its identity, version and ref are unchanged.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the name is no type name.</exception>
    public GesHandle WithProjection(string projection)
    {
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        if (projection.Length > 0 && !GesText.IsTypeName(projection)) throw new ArgumentException($"'{projection}' is no projection name.", nameof(projection));
        return string.Equals(projection, Projection, StringComparison.Ordinal) ? this : Derived(new GesHandle(TypeName, Id, Version, Ref, Part, IsKeyed, projection));
    }

    // A handle from wire parts that its schema already checked.
    internal static GesHandle FromWire(string typeName, GesValue id, GesValue version, GesValue part, bool isKeyed) => new(typeName, id, version, default, part, isKeyed);

    internal GesHandle WithoutVersion() => Version.IsNothing && Ref.IsNothing ? this : Derived(new GesHandle(TypeName, Id, default, default, Part, IsKeyed, Projection));

    // A checked version and a projection name at once, as narrowing needs them.
    internal GesHandle WithView(GesValue version, string projection) => Derived(new(TypeName, Id, version, default, Part, IsKeyed, projection));

    // A handle of the same object takes the hash this one computed.
    private GesHandle Derived(GesHandle handle)
    {
        handle._hash = _hash;
        return handle;
    }

    internal static GesHandle CreateWithRef(GesHandle handle, GesValue reference) => new(handle.TypeName, handle.Id, default, reference, handle.Part, handle.IsKeyed, handle.Projection);

    /// <summary>
    /// Reads the text form of a handle, a ref included, such as <c>@Drone:7~120</c>, <c>@Unit:drone.gnabblo~#live</c>, the attached
    /// <c>@UnitSlot:drone.gnabblo~3f2a…/1</c> or the keyed <c>@Stats:3/7~12</c>, whose version after the part marks it as keyed.
    /// </summary>
    /// <param name="text">The text form.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the text is no handle.</exception>
    public static GesHandle Parse(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        return TryRead(text, out var handle) ? handle! : throw new ArgumentException($"'{text}' is no handle.", nameof(text));
    }

    // Reads the text form through the scanner documents share; false for anything else.
    internal static bool TryRead(string text, out GesHandle? handle)
    {
        handle = null;
        if (text.Length == 0 || text[0] != '@' || GesHandleLiteral.Scan(text, 0, out var parts) != text.Length) return false;
        GesValue version = default, reference = default;
        switch (parts.Version)
        {
            case GesHandleLiteral.VersionForm.Revision: version = GesValue.GesInteger(parts.Revision); break;
            case GesHandleLiteral.VersionForm.Hash:
                var hex = parts.VersionText;
                var bytes = new byte[hex.Length / 2];
                for (var index = 0; index < bytes.Length; index++) bytes[index] = (byte)((HexDigit(hex[2 * index]) << 4) | HexDigit(hex[(2 * index) + 1]));
                version = GesValue.GesBytes(bytes);
                break;
            case GesHandleLiteral.VersionForm.Tag: reference = GesValue.GesTag(parts.VersionText); break;
            case GesHandleLiteral.VersionForm.Text: reference = GesValue.GesText(parts.VersionText); break;
        }

        handle = new GesHandle(parts.TypeName, Key(parts.Id), version, reference, parts.HasPart ? Key(parts.Part) : default, parts.VersionAfterPart);
        return true;

        static GesValue Key(GesHandleLiteral.Key key) => key.IsInteger ? GesValue.GesInteger(key.Integer) : GesValue.GesText(key.Text);
    }

    /// <summary>Writes the canonical text form, such as <c>@Drone:7~120</c>.</summary>
    /// <returns>The text form.</returns>
    public override string ToString()
    {
        var builder = new StringBuilder();
        Write(builder);
        return builder.ToString();
    }

    internal void Write(StringBuilder builder)
    {
        builder.Append('@').Append(TypeName).Append(':');
        WriteKey(Id, false, builder);
        if (IsKeyed)
        {
            builder.Append('/');
            WriteKey(Part, true, builder);
        }

        if (!Version.IsNothing)
        {
            builder.Append('~');
            if (Version.ValueKind == GesBytecodeTypeKind.Integer) builder.Append(Version.AsInteger().ToString(CultureInfo.InvariantCulture));
            else AppendHex(Version.AsBytes(), builder);
        }
        else if (!Ref.IsNothing)
        {
            builder.Append('~');
            if (Ref.ValueKind == GesBytecodeTypeKind.Tag) builder.Append('#').Append(Ref.AsText());
            else AppendQuoted(Ref.AsText(), builder);
        }

        if (!HasPart || IsKeyed) return;
        builder.Append('/');
        WriteKey(Part, true, builder);
    }

    /// <summary>Determines whether another handle has the same type and identity.</summary>
    /// <param name="other">The other handle.</param>
    /// <returns><see langword="true"/> when type and identity are equal.</returns>
    public bool Equals(GesHandle? other)
        => other is not null && (ReferenceEquals(this, other) || (string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) && KeyEquals(Id, other.Id) && KeyEquals(Part, other.Part)));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GesHandle other && Equals(other);

    // The hash of type and identity, computed at the first use; 0 until then. A handle is immutable, and caches of states
    // look it up on every read.
    private int _hash;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (_hash != 0) return _hash;
        var hash = new HashCode();
        hash.Add(TypeName, StringComparer.Ordinal);
        AddKey(ref hash, Id);
        AddKey(ref hash, Part);
        var computed = hash.ToHashCode();
        return _hash = computed == 0 ? 1 : computed;
    }

    /// <summary>Compares in key order: by type name in Unicode scalar order, then the id, integers numerically before Texts in scalar order, then the part, none first.</summary>
    /// <param name="other">The other handle; <see langword="null"/> sorts first.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesHandle? other)
    {
        if (other is null) return 1;
        if (ReferenceEquals(this, other)) return 0;
        var comparison = GesText.CompareScalarOrdinal(TypeName, other.TypeName);
        return comparison != 0 ? comparison : CompareKeys(this, other);
    }

    // The order of two handles of one type.
    internal static int CompareKeys(GesHandle left, GesHandle right)
    {
        if (ReferenceEquals(left, right)) return 0;
        var comparison = CompareKey(left.Id, right.Id);
        return comparison != 0 ? comparison : CompareKey(left.Part, right.Part);
    }

    private static string CheckTypeName(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return GesText.IsTypeName(typeName) ? typeName : throw new ArgumentException($"'{typeName}' is no handle type name.", nameof(typeName));
    }

    private static GesValue CheckKey(GesValue key, string parameter)
        => key.ValueKind is GesBytecodeTypeKind.Integer && key.Unit == GesQuantityUnit.UnitNone || key.ValueKind == GesBytecodeTypeKind.Text && GesText.GetInvalidUtf16Offset(key.AsText()) < 0
            ? key
            : throw new ArgumentException("A handle id or part is an integer Number or a Text.", parameter);

    private static GesValue CheckVersion(GesValue version, string parameter)
        => version.IsNothing ? default
            : version.ValueKind == GesBytecodeTypeKind.Integer && version.Unit == GesQuantityUnit.UnitNone || version.ValueKind == GesBytecodeTypeKind.Bytes && version.AsBytes().Length is 20 or 32
                ? version
                : throw new ArgumentException("A handle version is an integer Number or 20 or 32 Bytes.", parameter);

    internal static bool KeyEquals(GesValue left, GesValue right)
        => left.ValueKind == right.ValueKind && (left.ValueKind switch
        {
            GesBytecodeTypeKind.Integer => left.AsInteger() == right.AsInteger(),
            GesBytecodeTypeKind.Text => string.Equals(left.AsText(), right.AsText(), StringComparison.Ordinal),
            _ => true
        });

    private static void AddKey(ref HashCode hash, GesValue key)
    {
        if (key.ValueKind == GesBytecodeTypeKind.Integer) hash.Add(key.AsInteger());
        else if (key.ValueKind == GesBytecodeTypeKind.Text) hash.Add(key.AsText(), StringComparer.Ordinal);
    }

    internal static int CompareKey(in GesValue left, in GesValue right)
    {
        if (left.IsIdentical(in right)) return 0;
        if (left.ValueKind != right.ValueKind) return Rank(left).CompareTo(Rank(right));
        return left.ValueKind switch
        {
            GesBytecodeTypeKind.Integer => left.AsInteger().CompareTo(right.AsInteger()),
            GesBytecodeTypeKind.Text => GesText.CompareScalarOrdinal(left.AsText(), right.AsText()),
            _ => 0
        };

        static int Rank(GesValue key) => key.ValueKind switch { GesBytecodeTypeKind.Nothing => 0, GesBytecodeTypeKind.Integer => 1, _ => 2 };
    }

    private static int HexDigit(char character) => character <= '9' ? character - '0' : character - 'a' + 10;

    // The key of the handle's entry as a store document writes it: its text form without type, version and ref.
    internal void WriteStoreKey(StringBuilder builder)
    {
        WriteKey(Id, false, builder);
        if (!HasPart) return;
        builder.Append('/');
        WriteKey(Part, true, builder);
    }

    private static void WriteKey(GesValue key, bool isPart, StringBuilder builder)
    {
        if (key.ValueKind == GesBytecodeTypeKind.Integer)
        {
            builder.Append(key.AsInteger().ToString(CultureInfo.InvariantCulture));
            return;
        }

        var text = key.AsText();
        if (GesHandleLiteral.IsBare(text, isPart)) builder.Append(text);
        else AppendQuoted(text, builder);
    }

    private static void AppendQuoted(string text, StringBuilder builder) => builder.Append('\'').Append(text.Replace("'", "''")).Append('\'');

    internal static void AppendHex(ReadOnlySpan<byte> bytes, StringBuilder builder)
    {
        const string Digits = "0123456789abcdef";
        foreach (var value in bytes) builder.Append(Digits[value >> 4]).Append(Digits[value & 15]);
    }
}
