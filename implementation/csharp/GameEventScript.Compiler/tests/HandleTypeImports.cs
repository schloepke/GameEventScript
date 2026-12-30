// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Tests;

internal static class HandleTypeImports
{
    // Gives the builder a set, imports the named handle types of it, without names all, and marks what the sources may do with them.
    internal static GesProgramBuilder ImportHandles(this GesProgramBuilder builder, GesSchemaSet set, GesHandleAccess access = GesHandleAccess.Unknown, params string[] names)
    {
        if (names.Length == 0) names = [.. set.HandleTypes.Select(type => type.Name)];
        return builder.WithSchemas(set).WithImports([.. names.Select(name => "@" + name)]).WithHandleAccess(access, names);
    }
}
