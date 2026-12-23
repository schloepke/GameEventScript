// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Runtime.Values;

// A Record: its type name and either its fields or, for a lazy Record, the source that reads them on demand. Every reader
// of the whole Record goes through Map, which builds a lazy Record's fields once (specs/PublicApi.md#lazy-records).
internal sealed class GesCustomObject
{
    // A GesValueMap or a GesLazyRecord; one field keeps eager Records as small as before.
    private readonly object _fields;

    internal GesCustomObject(string typeName, GesValueMap map)
    {
        TypeName = typeName;
        _fields = map;
    }

    internal GesCustomObject(GesLazyRecord lazy)
    {
        TypeName = lazy.Shape.TypeName;
        _fields = lazy;
    }

    internal string TypeName { get; }

    // The fields as they are held: a GesValueMap or a GesLazyRecord.
    internal object Fields => _fields;

    internal GesValueMap Map => _fields as GesValueMap ?? ((GesLazyRecord)_fields).Map;

    // The lazy form, also after its map is built, otherwise null.
    internal GesLazyRecord? Lazy => _fields as GesLazyRecord;

    // The number of fields, which a lazy Record knows without building its map.
    internal int Length => _fields is GesValueMap map ? map.Length : ((GesLazyRecord)_fields).Count;

    // One field by name, read through the source of a lazy Record without building its map.
    internal GesValue? Get(string name) => _fields is GesValueMap map ? map.Get(name) : ((GesLazyRecord)_fields).Get(name);
}
