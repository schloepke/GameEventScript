// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// The schemas of `document check --schema`: the given sources read as one schema set, against which each document with
// a header is checked. `:Schema(:Name)` names a schema of the set, or else a built-in schema (ToolBuiltinSchemas), which
// documents also name without --schema. `:Schema('file.gess')` names a file relative to the document, which must be one
// of the given sources; the set then names that source by the header's text, as the runtime matches a file header against
// source names, and every other source by its full path, so no two sources collide.
internal sealed class ToolDocumentSchemas
{
    // Without --schema: only the built-in schemas.
    internal static readonly ToolDocumentSchemas Builtin = new([]);

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly GesSchemaSource[] _sources;
    private readonly string[] _fullPaths;
    private readonly GesSchemaSet? _set;
    private readonly Dictionary<(int Source, string Name), GesSchemaSet> _fileSets = [];

    private ToolDocumentSchemas(GesSchemaSource[] sources)
    {
        _sources = sources;
        _fullPaths = Array.ConvertAll(sources, source => Path.GetFullPath(source.Name));
        _set = sources.Length == 0 ? null : ToolBuiltinSchemas.Parse(sources);
    }

    // The schema set of `--schema`, or null without the option; a schema error throws as for compile.
    internal static ToolDocumentSchemas? Load(IReadOnlyList<string> arguments, ref string? activePath)
        => ToolSchemas.Sources(arguments, ref activePath) is { } sources ? new ToolDocumentSchemas(sources) : null;

    // The handle type of the set with this name, or null.
    internal GesHandleType? HandleType(string name)
    {
        foreach (var type in _set!.HandleTypes)
            if (type.Name == name) return type;
        return null;
    }

    // The schema header of a document: its kind and the schema or file it names; None for a document without one.
    internal static (GesDocumentSchemaSyntax Kind, string Name) Header(string text)
    {
        var header = GesDocumentReader.Read(text, references: true);
        return (header.Schema, header.SchemaName);
    }

    // Whether a document with this header is checked against a schema: a file header with --schema, a type header with
    // --schema or naming a built-in schema. Other documents are only read.
    internal bool Checks((GesDocumentSchemaSyntax Kind, string Name) header)
        => header.Kind switch
        {
            GesDocumentSchemaSyntax.Type => _set is not null || ToolBuiltinSchemas.Find(header.Name) is not null,
            GesDocumentSchemaSyntax.File => _set is not null,
            _ => false
        };

    // Checks a document with a schema header against that schema and reports the first error, a reading error included; a
    // document without a header has nothing to check against.
    internal bool Check(string path, string text, (GesDocumentSchemaSyntax Kind, string Name) header)
        => Run(path, header, set =>
        {
            set.CheckDocument(text);
            return "";
        }) is not null;

    // Prints a document with a schema header in the recommended layout, its bare names written bare again, or reports the
    // first error of its check and returns null.
    internal string? Format(string path, string text, (GesDocumentSchemaSyntax Kind, string Name) header, GesDocumentFormat format)
        => Run(path, header, set => set.FormatDocument(text, format));

    // Runs an action on the set the header names and reports its schema error; null when it fails.
    private string? Run(string path, (GesDocumentSchemaSyntax Kind, string Name) header, Func<GesSchemaSet, string> action)
    {
        try
        {
            switch (header.Kind)
            {
                case GesDocumentSchemaSyntax.None:
                    return "";
                case GesDocumentSchemaSyntax.Type:
                    // The set of --schema when it declares the schema, else a built-in schema, else the set's error.
                    return action(_set is not null && Declares(_set, header.Name) ? _set : ToolBuiltinSchemas.Find(header.Name)?.Set ?? _set!);
                default:
                    if (FileSet(path, header.Name) is not { } set)
                    {
                        Console.Error.WriteLine($"{path}: error schema.unknownName: The schema file '{header.Name}' is none of the files given with --schema.");
                        return null;
                    }
                    return action(set);
            }
        }
        catch (GesSchemaException exception)
        {
            var place = exception.Line > 0 && exception.SourceName.Length == 0 ? $"{path}({exception.Line},{exception.Column})"
                : exception.Line > 0 ? $"{exception.SourceName}({exception.Line},{exception.Column})"
                : path;
            Console.Error.WriteLine($"{place}: error {exception.Code}: {exception.Message}");
            return null;
        }
    }

    private static bool Declares(GesSchemaSet set, string name)
    {
        foreach (var schema in set.Schemas)
            if (schema.Kind == GesSchemaKind.Schema && schema.Name == name) return true;
        return false;
    }

    // The set for a file header, or null when the file is none of the given sources.
    private GesSchemaSet? FileSet(string path, string name)
    {
        var fullPath = Path.GetFullPath(name, Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (_set is null) return null;
        var index = Array.FindIndex(_fullPaths, candidate => string.Equals(candidate, fullPath, PathComparison));
        if (index < 0) return null;
        if (_fileSets.TryGetValue((index, name), out var set)) return set;
        var sources = new GesSchemaSource[_sources.Length];
        for (var other = 0; other < sources.Length; other++)
            sources[other] = new GesSchemaSource(other == index ? name : _fullPaths[other], _sources[other].Text);
        set = ToolBuiltinSchemas.Parse(sources);
        _fileSets.Add((index, name), set);
        return set;
    }
}
