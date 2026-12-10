// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Values;

// The payload of a handler set value: distinct signatures in their given order (specs/Language.md#handler-sets).
internal sealed class GesHandlerSetValue : IReadOnlyList<GesMessageSignature>, IEquatable<GesHandlerSetValue>
{
    private readonly GesMessageSignature[] _signatures;
    private string? _text;

    private GesHandlerSetValue(GesMessageSignature[] signatures) => _signatures = signatures;

    internal static readonly GesHandlerSetValue Empty = new([]);

    // Takes ownership of the array; null when a signature repeats.
    internal static GesHandlerSetValue? FromOwned(GesMessageSignature[] signatures)
    {
        if (signatures.Length == 0) return Empty;
        for (var i = 1; i < signatures.Length; i++)
            for (var j = 0; j < i; j++)
                if (signatures[i].Equals(signatures[j]))
                    return null;
        return new GesHandlerSetValue(signatures);
    }

    public int Count => _signatures.Length;

    public GesMessageSignature this[int index] => _signatures[index];

    internal bool Contains(GesMessageSignature signature)
    {
        foreach (var candidate in _signatures)
            if (candidate.Equals(signature))
                return true;
        return false;
    }

    // `:HandlerSet(SetLevel(level), Stop())`, the canonical text that also orders handler sets.
    internal string Text => _text ??= CreateText();

    private string CreateText()
    {
        var builder = new StringBuilder(":HandlerSet(");
        for (var i = 0; i < _signatures.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append(_signatures[i].SignatureId.Replace(",", ", "));
        }

        return builder.Append(')').ToString();
    }

    public bool Equals(GesHandlerSetValue? other)
    {
        if (other is null || other._signatures.Length != _signatures.Length) return false;
        for (var i = 0; i < _signatures.Length; i++)
            if (!_signatures[i].Equals(other._signatures[i]))
                return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is GesHandlerSetValue other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var signature in _signatures) hash.Add(signature);
        return hash.ToHashCode();
    }

    public IEnumerator<GesMessageSignature> GetEnumerator() => ((IEnumerable<GesMessageSignature>)_signatures).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal static int Compare(GesHandlerSetValue left, GesHandlerSetValue right) => GesText.CompareScalarOrdinal(left.Text, right.Text);
}
