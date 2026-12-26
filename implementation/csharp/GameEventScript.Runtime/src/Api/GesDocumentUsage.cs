// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>
/// How much of its limits a document text uses, as <see cref="GesDocumentLimits.Measure"/> counted it
/// (specs/HostRuntime.md#store-document-limits).
/// </summary>
public sealed class GesDocumentUsage
{
    internal GesDocumentUsage(int inputScalars, int items, GesDocumentLimits limits)
    {
        InputScalars = inputScalars;
        Items = items;
        Limits = limits;
    }

    /// <summary>Gets the exact number of Unicode scalars of the text, which <see cref="GesDocumentLimits.MaxInputScalars"/> limits.</summary>
    public int InputScalars { get; }

    /// <summary>Gets the exact number of entries and items of the text, which <see cref="GesDocumentLimits.MaxItems"/> limits.</summary>
    public int Items { get; }

    /// <summary>Gets the limits the text was measured with.</summary>
    public GesDocumentLimits Limits { get; }

    /// <summary>
    /// Gets how much of the limit that is closer the text uses, in percent and rounded up: at most 100 exactly when the text is
    /// within both limits, and 0 for an empty text or without limits.
    /// </summary>
    public int Percent => Math.Max(Share(InputScalars, Limits.MaxInputScalars), Share(Items, Limits.MaxItems));

    private static int Share(int count, int limit) => limit <= 0 ? 0 : (int)Math.Min(int.MaxValue, ((count * 100L) + limit - 1) / limit);
}
