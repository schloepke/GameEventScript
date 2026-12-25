// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// How large each document text of a store may be: a store file, a file it imports and a state document
/// (specs/HostRuntime.md#store-document-limits). How deep values nest is fixed and no option.
/// </summary>
public sealed class GesDocumentLimits
{
    // The limits of a host's stores. No other code spells these numbers.
    private const int StoreInputScalars = 16_777_216;
    private const int StoreItems = 1_048_576;

    /// <summary>The limits of every document, which are those of the literal parsing API; also those of a new instance.</summary>
    public static GesDocumentLimits Default { get; } = new();

    /// <summary>The larger limits a host loads and prints its stores with unless it is given others.</summary>
    public static GesDocumentLimits Stores { get; } = new() { MaxInputScalars = StoreInputScalars, MaxItems = StoreItems };

    /// <summary>Specifies the most Unicode scalars of one text; 0 or less means no limit.</summary>
    /// <remarks>Reading a longer text is <c>document.limitExceeded</c> with the limit name <c>MaxLiteralInputScalars</c>.</remarks>
    public int MaxInputScalars { get; init; } = GesDocumentReader.MaximumInputScalars;

    /// <summary>Specifies the most entries and items of one text, all types and nested values together; 0 or less means no limit.</summary>
    /// <remarks>One more is <c>document.limitExceeded</c> with the limit name <c>MaxLiteralItems</c>. Items take far more memory
    /// than characters while a text is read, so this limit bounds the memory a foreign text can ask for.</remarks>
    public int MaxItems { get; init; } = GesDocumentReader.MaximumItems;

    // The limits as the reader takes them: no text has more scalars or items than an Int32 counts.
    internal int Scalars => MaxInputScalars > 0 ? MaxInputScalars : int.MaxValue;

    internal int Items => MaxItems > 0 ? MaxItems : int.MaxValue;
}
