// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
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

    /// <summary>
    /// Measures how much of these limits a document text uses, for example one a host has just printed, so that an application can
    /// warn before a print is refused (specs/HostRuntime.md#store-document-limits).
    /// </summary>
    /// <remarks>
    /// The numbers are exact, those every read of the text compares with its limits. Counting the items reads the whole text once,
    /// without building its values, and takes the time and memory of that; a text beyond the limits is measured as well. Nothing is
    /// kept. A text never has more items than characters, so one much shorter than both limits needs no measurement.
    /// </remarks>
    /// <param name="text">A store document or any other document; an empty text uses nothing.</param>
    /// <returns>The characters and items of the text and these limits.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesDocumentException">
    /// The text is no document that can be read, or nests too deep, so its items cannot be counted. A text that
    /// <see cref="GameEventScriptHost.PrintStores"/> or <see cref="GesStorageCommit.PrintStores"/> returned never fails.
    /// </exception>
    public GesDocumentUsage Measure(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        var (items, diagnostic) = GesDocumentReader.CountItems(text);
        if (diagnostic is null) return new GesDocumentUsage(GesText.CountScalars(text), items, this);
        var (line, column) = GesDocumentSyntax.Location(text, diagnostic.Start);
        throw new GesDocumentException(diagnostic.Code, line, column, diagnostic.LimitName, diagnostic.LimitValue);
    }

    // The limits as the reader takes them: no text has more scalars or items than an Int32 counts.
    internal int Scalars => MaxInputScalars > 0 ? MaxInputScalars : int.MaxValue;

    internal int Items => MaxItems > 0 ? MaxItems : int.MaxValue;
}
