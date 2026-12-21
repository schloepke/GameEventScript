// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

public readonly partial struct GesHandleKey
{
    /// <summary>
    /// Gets whether a value is a key of this form: an integer Number in the range, a Text of at most <see cref="MaxLength"/>
    /// UTF-8 bytes, or for an id of several values only the canonical text of such a value
    /// (specs/Schemas.md#ids-of-several-values). The check allocates nothing.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Whether a handle may have the value as its id or part.</returns>
    public bool Takes(GesValue value)
    {
        if (Form is not null) return value.ValueKind == GesBytecodeTypeKind.Text && Form.Accepts(value.AsText());
        if (IsText) return value.ValueKind == GesBytecodeTypeKind.Text && Encoding.UTF8.GetByteCount(value.AsText()) <= MaxLength;
        return value.ValueKind == GesBytecodeTypeKind.Integer && value.AsInteger() >= Minimum && value.AsInteger() <= Maximum;
    }
}

public sealed partial class GesHandleType
{
    /// <summary>
    /// Creates the handle of this type with an id of a value (specs/Schemas.md#ids-of-several-values): a List, whose order and
    /// repeats do not count, or a Record or Map of the fields, whose defaults are filled in, each number rounded to its step;
    /// for a Number or Text id that value. For a type with a root and without a part it is the root's id.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The handle, without a version; its <see cref="GesHandle.Id"/> is the canonical text.</returns>
    /// <exception cref="ArgumentException">Thrown when the id does not take the value, or when the type has a part, which the root's handle and <see cref="GesHandle.CreateKeyed"/> or <see cref="GesHandle.CreateAttached"/> give.</exception>
    public GesHandle CreateHandle(GesValue value)
    {
        if (Part is not null) throw new ArgumentException($"@{Name} has a part, so a handle of it is created from one of its root.", nameof(value));
        GesValue id;
        if (_idForm is not null)
        {
            try { id = GesValue.GesText(_idForm.Text(value)); }
            catch (GesIdException exception) { throw new ArgumentException($"The id of @{Name} does not take the value: {exception.Message}.", nameof(value)); }
        }
        else
        {
            // A whole binary64 is an integer, as in an integer field.
            id = value.ValueKind == GesBytecodeTypeKind.Float && value.AsNumeric == Math.Floor(value.AsNumeric) && Math.Abs(value.AsNumeric) < 1e18
                ? GesValue.GesInteger((long)value.AsNumeric, value.ValueUnit) : value;
            if (id.ValueUnit != GesQuantityUnit.UnitNone || !Id!.Value.Takes(id)) throw new ArgumentException($"The id of @{Name} does not take the value.", nameof(value));
        }

        return IsKeyed ? GesHandle.CreateKeyed(Name, GesHandle.Create(Root!.Name, id)) : GesHandle.Create(Name, id);
    }

    /// <summary>
    /// Gets the value of the id of a handle of this type (specs/Schemas.md#ids-of-several-values): the sorted List or the Record
    /// its text stands for, or the Number or Text id itself; for a type with a root the value of the root's id.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The value, from which <see cref="CreateHandle"/> gives the same id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="handle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the handle has another type or no id of it.</exception>
    public GesValue IdValue(GesHandle handle)
    {
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        if (handle.TypeName != Name) throw new ArgumentException($"{handle} is no handle of @{Name}.", nameof(handle));
        if (!(Root ?? this).Id!.Value.Takes(handle.Id)) throw new ArgumentException($"{handle} has no id of @{Name}.", nameof(handle));
        return _idForm is null ? handle.Id : _idForm.Value(handle.Id.AsText());
    }
}
