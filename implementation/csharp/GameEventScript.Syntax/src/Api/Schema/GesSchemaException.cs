// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>
/// A schema source or a binding that breaks a rule. Callers branch on <see cref="Code"/>, a stable <c>schema.*</c> code;
/// the message is informative text.
/// </summary>
public sealed class GesSchemaException : Exception
{
    internal GesSchemaException(string code, string sourceName, int line, int column, string message, GesSourceLocation? other = null) : base(message)
    {
        Code = code;
        SourceName = sourceName;
        Line = line;
        Column = column;
        Other = other;
    }

    /// <summary>Gets the stable <c>schema.*</c> code.</summary>
    public string Code { get; }

    /// <summary>Gets the name of the source the error is in.</summary>
    public string SourceName { get; }

    /// <summary>Gets the one-based line, or 0 when the error has no position.</summary>
    public int Line { get; }

    /// <summary>Gets the one-based Unicode-scalar column, or 0 when the error has no position.</summary>
    public int Column { get; }

    /// <summary>
    /// Gets the other declaration a conflict involves, such as the first of two shared constants of one name, or
    /// <see langword="null"/>; its <see cref="GesSourceLocation.ModuleName"/> is empty.
    /// </summary>
    public GesSourceLocation? Other { get; }
}
