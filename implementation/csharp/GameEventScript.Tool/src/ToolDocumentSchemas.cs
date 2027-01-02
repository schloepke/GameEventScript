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
    internal static readonly ToolDocumentSchemas Builtin = new(ToolFiles.Disk, [], null);

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly ToolFiles _files;
    private readonly GesSchemaSource[] _sources;
    private readonly string[] _fullPaths;
    private readonly GesSchemaSet? _set;
    private readonly Dictionary<(int Source, string Name), GesSchemaSet> _fileSets = [];

    // The values of --param, which the checks of documents against the set use.
    private GesSchemaParameters? _parameters;

    // The sources with the set they make, null without any.
    internal ToolDocumentSchemas(ToolFiles files, GesSchemaSource[] sources, GesSchemaSet? set)
    {
        _files = files;
        _sources = sources;
        _fullPaths = Array.ConvertAll(sources, source => files.Full(source.Name));
        _set = set;
    }

    // The schema set of `--schema`, or null without the option; a schema error throws as for compile.
    internal static ToolDocumentSchemas? Load(IReadOnlyList<string> arguments, ref string? activePath)
        => ToolSchemas.Sources(ToolFiles.Disk, arguments, ref activePath) is { } sources ? new ToolDocumentSchemas(ToolFiles.Disk, sources, ToolBuiltinSchemas.Parse(sources)) : null;

    // Binds the values of --param, each written name=literal (specs/Build.md#parameters): a source of the set must declare the
    // parameter, and the literal must have its kind and unit. Returns the first that does not fit.
    internal ToolFinding? BindParameters(IReadOnlyList<string> parameters)
    {
        if (parameters.Count == 0) return null;
        var declarations = new Dictionary<string, (GesSchemaTypeSyntax Type, string Source)>(StringComparer.Ordinal);
        foreach (var source in _sources)
            foreach (var declaration in GesSchemaSourceReader.Read(source.Text).Declarations)
                if (declaration.Kind == GesSchemaDeclarationKind.Parameter && declaration.Type is { } type) declarations.TryAdd(declaration.Name, (type, source.Name));
        var values = new GesSchemaParameters();
        foreach (var parameter in parameters)
        {
            var separator = parameter.IndexOf('=');
            var name = parameter[..separator];
            var literal = parameter[(separator + 1)..];
            if (!declarations.TryGetValue(name, out var declared))
                return new ToolFinding(null, "build.unknownParameter", $"No source of --schema declares the parameter '{name}'.");
            if (BuildInputs.TypeError(name, literal, "no literal", declared) is { } message) return new ToolFinding(null, "build.parameterType", message);
            values.With(name, literal);
        }
        _parameters = values;
        return null;
    }

    // The handle type of the set with this name, or null.
    internal GesHandleType? HandleType(string name)
    {
        foreach (var type in _set!.HandleTypes)
            if (type.Name == name) return type;
        return null;
    }

    // The schema header of a document: its kind and the schema or file it names; None for a document without one.
    internal static (GesDocumentSchemaSyntax Kind, string Name) Header(string text) => GesDocumentReader.ReadHeader(text);

    // Whether the name is the state of a handle type the set declares.
    internal bool IsState(string name)
    {
        if (_set is null) return false;
        foreach (var type in _set.HandleTypes)
            if (type.StateName == name) return true;
        return false;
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

    // Every error of a document with a schema header against that schema, reading errors included; a document without a header
    // has nothing to check against.
    internal IReadOnlyList<ToolFinding> Check(string path, string text, (GesDocumentSchemaSyntax Kind, string Name) header, GesDocumentLimits limits)
        => Run(path, header, set =>
        {
            var validation = set.ValidateDocument(text, set == _set || _fileSets.ContainsValue(set) ? _parameters : null, limits);
            return ("", [.. ToolDocuments.Findings(path, validation.Diagnostics)]);
        }).Findings;

    // Prints a document with a schema header in the recommended layout, its bare names written bare again, or reports the
    // first error of its check and returns null.
    internal string? Format(string path, string text, (GesDocumentSchemaSyntax Kind, string Name) header, GesDocumentFormat format)
    {
        var (formatted, findings) = Run(path, header, set => (set.FormatDocument(text, format, GesDocumentLimits.Stores), []));
        ToolFinding.Print(findings);
        return formatted;
    }

    // Runs an action on the set the header names, or gives its schema error.
    private (string? Text, IReadOnlyList<ToolFinding> Findings) Run(string path, (GesDocumentSchemaSyntax Kind, string Name) header, Func<GesSchemaSet, (string? Text, IReadOnlyList<ToolFinding> Findings)> action)
    {
        try
        {
            switch (header.Kind)
            {
                case GesDocumentSchemaSyntax.None:
                    return ("", []);
                case GesDocumentSchemaSyntax.Type:
                    // The set of --schema when it declares the schema, else a built-in schema, else the set's error.
                    return action(_set is not null && Declares(_set, header.Name) ? _set : ToolBuiltinSchemas.Find(header.Name)?.Set ?? _set!);
                default:
                    return FileSet(path, header.Name) is { } set ? action(set)
                        : (null, [new ToolFinding(path, "schema.unknownName", $"The schema file '{header.Name}' is none of the files given with --schema.")]);
            }
        }
        catch (GesSchemaException exception)
        {
            return (null, [.. ToolDocuments.Findings(path, exception.Diagnostics)]);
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
        var fullPath = Path.GetFullPath(name, Path.GetDirectoryName(_files.Full(path))!);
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
