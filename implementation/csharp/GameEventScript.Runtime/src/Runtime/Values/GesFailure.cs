// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Runtime.Values;

/// <summary>
/// The tag and the details of a failure that has details (specs/Language.md#failures). A failure without details keeps its tag's
/// text itself in the value, as a Tag does, and the word of the tag stands in the value's numeric word in both cases.
/// </summary>
internal sealed class GesFailure(string tag, GesValue details)
{
    internal string Tag { get; } = tag;

    // A Map or a Record.
    internal GesValue Details { get; } = details;

    // The nesting depth and marks of the failure, which is one level above its details (specs/HostRuntime.md#value-nesting).
    internal long ContainerWord { get; } = GesValue.ContainerDepth([details]) | GesValue.HoldsFailureBit;
}
