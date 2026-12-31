// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Compiler;

// The schema modules that every compiler ships, `ges.geometry` and `ges.host` (specs/Schemas.md#modules-of-ges). They stand beside the
// schema set of a compilation, not in it.
internal static partial class GesSchemaLibrary
{
    // The name of each module with its source.
    internal static IReadOnlyList<(string Module, GesSchemaSource Source)> Modules { get; } =
        [("ges.geometry", new GesSchemaSource("Geometry.gess", GeometryText)), ("ges.host", new GesSchemaSource("Host.gess", HostText))];

    // Both modules, read once per process when a compilation first needs them: the runtime initializes a type once, whatever thread
    // asks first, so this needs no lock of its own.
    internal static GesSchemaSet Set => Parsed.Set;

    private static class Parsed
    {
        internal static readonly GesSchemaSet Set = GesSchemaSet.ParseBuiltin(Modules[0].Source, Modules[1].Source);
    }
}
