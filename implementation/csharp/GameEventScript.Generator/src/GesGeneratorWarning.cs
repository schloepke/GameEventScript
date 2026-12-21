// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Generator;

/// <summary>
/// A remark on a generation that succeeds, such as a declaration whose generated code supports it only in part. Callers
/// branch on <see cref="Code"/>, a stable <c>generate.*</c> code; the message is informative text.
/// </summary>
public sealed class GesGeneratorWarning
{
    internal const string ClientOwnedStore = "generate.clientOwnedStore";

    internal GesGeneratorWarning(string code, string message)
    {
        Code = code;
        Message = message;
    }

    /// <summary>Gets the stable <c>generate.*</c> code.</summary>
    public string Code { get; }

    /// <summary>Gets the informative text, not a portable comparison value.</summary>
    public string Message { get; }
}
