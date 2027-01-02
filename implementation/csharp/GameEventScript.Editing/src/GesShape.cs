// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

internal enum GesShapeKind : byte
{
    Other,
    // A schema, projection, external type or a record of the script, by name.
    Type,
    Handle,
    Message,
    List,
    Map,
    Tag,
    Boolean
}

// One alternative of what a value is known to be. A value has a list of them, which is empty when nothing is known.
internal sealed record GesShape(GesShapeKind Kind, string Name = "")
{
    internal static readonly IReadOnlyList<GesShape> Unknown = [];

    // The projection that a handle is read through.
    internal string Projection { get; init; } = "";

    // The elements of a List or the values of a Map.
    internal IReadOnlyList<GesShape> Element { get; init; } = Unknown;

    // The tags of a closed Tag and, for the values of `:Flags`, the members of a Map.
    internal IReadOnlyList<GesEditTag>? Tags { get; init; }

    // The type as a schema writes it, with its source.
    internal GesSchemaTypeSyntax? Syntax { get; init; }

    internal GesSchemaText? Source { get; init; }
}

// A tag of a closed set and where it is declared.
internal readonly record struct GesEditTag(string Name, GesEditPlace Place)
{
    internal string Key => $"tag:{Place.Source.Name}:{Place.Start}";
}

// A field of a type or an argument of a message, as it is seen in one place: a taken field keeps the key of its source.
internal sealed class GesFieldInfo(string key, string owner, string name, GesEditText source, int start)
{
    internal string Key { get; } = key;

    // `:Unit` or `Hit`, the declaration that writes the field.
    internal string Owner { get; } = owner;

    internal string Name { get; } = name;

    internal GesEditText Source { get; } = source;

    // Where the name stands.
    internal int Start { get; } = start;

    // Where the field begins and ends.
    internal int From { get; init; }

    internal int To { get; init; }

    internal bool IsUnlabeled { get; init; }

    internal bool IsComputed { get; init; }

    // Whether a value may leave it out.
    internal bool IsOptional { get; init; }

    // The field that names an element of its List.
    internal bool IsKey { get; init; }

    internal GesSchemaBlockPart Block { get; init; }

    // The type of a field that a schema declares.
    internal IReadOnlyList<GesSchemaTypeSyntax> Alternatives { get; init; } = [];

    // The tokens of the type of a field that a script declares.
    internal (int Start, int End) ScriptType { get; init; }

    // What a field of a record of the language is known to be.
    internal IReadOnlyList<GesShape>? BuiltIn { get; init; }

    internal GesFieldInfo As(string key, IReadOnlyList<GesShape> shapes)
        => new(key, Owner, Name, Source, Start) { From = From, To = To, IsOptional = IsOptional, IsKey = IsKey, Block = Block, Alternatives = Alternatives, BuiltIn = shapes };

    // The field as it is written behind its name and colon, on one line.
    internal string Detail
    {
        get
        {
            var start = Start + Name.Length;
            while (start < To && Source.Text[start] is ' ' or '\t') start++;
            if (start >= To || Source.Text[start] != ':') return "";
            var text = Source.Text.Substring(start + 1, To - start - 1).Trim();
            var line = text.IndexOfAny(['\r', '\n']);
            if (line >= 0) text = text.Substring(0, line).TrimEnd() + " ...";
            return text.Length > 100 ? text.Substring(0, 97) + "..." : text;
        }
    }
}
