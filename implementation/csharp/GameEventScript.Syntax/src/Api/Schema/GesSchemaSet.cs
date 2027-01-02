// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>A named schema source text.</summary>
public readonly struct GesSchemaSource
{
    /// <summary>Creates a source.</summary>
    /// <param name="name">The name that errors report, such as a file name.</param>
    /// <param name="text">The source text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    public GesSchemaSource(string name, string text)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>Gets the name that errors report.</summary>
    public string Name { get; }

    /// <summary>Gets the source text.</summary>
    public string Text { get; }
}

/// <summary>
/// Validated schema sources. A set is immutable and can be bound any number of times, also with different parameter
/// values within one session.
/// </summary>
public sealed partial class GesSchemaSet
{
    private const int MaximumNesting = 32;
    // A Flags field holds its members in one 64-bit mask.
    internal const int MaximumFlagCount = 64;

    // The label under which the message of a set with parameters is carried.
    internal const string MessageLabel = "message";

    private readonly List<GesSchemaSource> _sources;
    // Schemas and message sets share one namespace; messages have their own.
    private readonly Dictionary<string, GesResolvedDeclaration> _declarations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesResolvedDeclaration> _messages = new(StringComparer.Ordinal);
    private readonly List<GesResolvedDeclaration> _ordered = [];
    // The sources that declare the tag sets and named types, which have no public description, and the networks.
    private readonly Dictionary<string, GesFileScope> _tagSetSources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unionNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesNetwork> _networks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesFileScope> _networkSources = new(StringComparer.Ordinal);
    // Handle types, always written with `@`, have a namespace of their own.
    private readonly Dictionary<string, GesResolvedHandle> _handles = new(StringComparer.Ordinal);
    private readonly List<GesResolvedHandle> _orderedHandles = [];
    private readonly GesExtensionNames _extensions = new();
    // The named types of all sources, resolved once the set is read.
    private GesNamedUnions _namedTypes = new();

    // How many of the first sources may declare reserved names; what extends a built-in set may not.
    private readonly int _builtinCount;

    private GesSchemaSet(List<GesSchemaSource> sources, bool builtin, int builtinCount)
    {
        _sources = sources;
        Builtin = builtin;
        _builtinCount = builtinCount;
    }

    // Whether other sources, which nobody knows, belong to the set.
    private bool _isAlone;

    // Whether `extend schema` blocks add nothing here, as in the set the generators read.
    private bool _plain;
    private GesSchemaSet? _withoutAdded;

    // The same sources without the fields that `extend schema` blocks add, which generated code follows; this set when none adds any.
    internal GesSchemaSet WithoutAddedFields
    {
        get
        {
            if (_plain || !_ordered.Exists(declaration => declaration.Added.Length > 0)) return this;
            if (_withoutAdded is { } known) return known;
            var set = new GesSchemaSet(_sources, Builtin, _builtinCount) { _plain = true };
            set.Load();
            return _withoutAdded = set;
        }
    }

    // The names of every type the set declares, for normalizing a value of one of them.
    internal IReadOnlyDictionary<string, GesResolvedDeclaration> TypeDeclarations => _declarations;

    // Which schemas are open or hold an open one at any depth, so that only values of these can hold a field their schema does not
    // declare (specs/Schemas.md#added-fields).
    private void MarkOpen()
    {
        foreach (var declaration in _ordered)
        {
            if (!declaration.Syntax.Open) continue;
            declaration.ReachesOpen = true;
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in declaration.Declared) known.Add(field.Name);
            foreach (var computed in declaration.Computed) known.Add(computed.Name);
            declaration.OpenNames = known;
        }

        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var declaration in _ordered)
            {
                if (declaration.ReachesOpen || !Array.Exists(declaration.Fields, field => Array.Exists(field.Alternatives, type => type.ReachesOpen))) continue;
                declaration.ReachesOpen = true;
                changed = true;
            }
        }
    }

    // Which schemas hold a type with a `:Failure` alternative at any depth, so that only values of these can keep a failure
    // (specs/Schemas.md#failures).
    private void MarkFailures()
    {
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var declaration in _ordered)
            {
                if (declaration.ReachesFailure || !Array.Exists(declaration.Fields, field => Array.Exists(field.Alternatives, type => type.ReachesFailure))) continue;
                declaration.ReachesFailure = true;
                changed = true;
            }
        }
    }

    // The set wire code for the roots is generated from; a root that reaches added fields fails as it does when it binds, which the
    // generated code would otherwise only do when it runs.
    internal GesSchemaSet ForWireCode(IReadOnlyList<string> roots)
    {
        foreach (var root in roots)
            if (_ordered.Find(declaration => declaration.Name == root) is { } declaration) GesSchemaBinder.RefuseAddedFields(declaration);
        return WithoutAddedFields;
    }

    // The sources as given, which generated code embeds to convert to and from GES values.
    internal IReadOnlyList<GesSchemaSource> Sources => _sources;

    // Whether the sources are GES's own schemas, which alone may declare names that begin with `Ges` and an uppercase
    // letter (specs/Schemas.md#reserved-names), or extend such a set; generated code of such a set parses its embedded
    // sources alike.
    internal bool Builtin { get; }

    /// <summary>Reads and validates one or several sources. References resolve across all of them.</summary>
    /// <param name="sources">The sources.</param>
    /// <returns>The validated set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">The sources have errors, which it lists; they are those of <see cref="Validate(GesSchemaSource[])"/>.</exception>
    public static GesSchemaSet Parse(params GesSchemaSource[] sources)
    {
        if (sources is null) throw new ArgumentNullException(nameof(sources));
        var set = new GesSchemaSet(new List<GesSchemaSource>(sources), builtin: false, builtinCount: 0);
        set.Load();
        return set;
    }

    /// <summary>
    /// Reads and validates further sources together with those of a set: the result is what <see cref="Parse(GesSchemaSource[])"/> gives
    /// for the sources of <paramref name="baseSet"/> followed by <paramref name="sources"/>, so the new declarations may refer to those of
    /// the set. The set itself stays as it is, and the result can be extended again. Every call reads all sources, so pass all further
    /// sources at once.
    /// </summary>
    /// <param name="baseSet">The set to build on.</param>
    /// <param name="sources">The further sources; without any, the result declares what <paramref name="baseSet"/> does.</param>
    /// <returns>The new, validated set.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseSet"/> or <paramref name="sources"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">The further sources have errors, alone or together with the set, which it lists.</exception>
    public static GesSchemaSet Extend(GesSchemaSet baseSet, params GesSchemaSource[] sources)
    {
        if (baseSet is null) throw new ArgumentNullException(nameof(baseSet));
        if (sources is null) throw new ArgumentNullException(nameof(sources));
        var all = new List<GesSchemaSource>(baseSet._sources.Count + sources.Length);
        all.AddRange(baseSet._sources);
        all.AddRange(sources);
        var set = new GesSchemaSet(all, baseSet.Builtin, baseSet._builtinCount);
        set.Load();
        return set;
    }

    /// <summary>
    /// Reads and validates one or several sources as <see cref="Parse(GesSchemaSource[])"/> does and returns what is wrong with them instead of
    /// throwing it: every error of every source, without those that only follow from another one (specs/Schemas.md#hidden-errors).
    /// </summary>
    /// <param name="sources">The sources.</param>
    /// <returns>The set or its errors.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is <see langword="null"/>.</exception>
    public static GesSchemaValidation Validate(params GesSchemaSource[] sources)
    {
        try { return new GesSchemaValidation(Parse(sources)); }
        catch (GesSchemaException exception) { return new GesSchemaValidation(exception, [.. sources]); }
    }

    /// <summary>
    /// Reads and validates further sources together with those of a set as <see cref="Extend"/> does and returns what is wrong with them instead
    /// of throwing it.
    /// </summary>
    /// <param name="baseSet">The set to build on, which stays as it is.</param>
    /// <param name="sources">The further sources.</param>
    /// <returns>The new set or its errors.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="baseSet"/> or <paramref name="sources"/> is <see langword="null"/>.</exception>
    public static GesSchemaValidation Validate(GesSchemaSet baseSet, params GesSchemaSource[] sources)
    {
        try { return new GesSchemaValidation(Extend(baseSet, sources)); }
        catch (GesSchemaException exception) { return new GesSchemaValidation(exception, [.. baseSet._sources, .. sources]); }
    }

    // What is wrong with one source of an unknown set, for editors: another source may declare each name that this one does not, as if broken
    // text did (specs/Schemas.md#hidden-errors).
    internal static IReadOnlyList<GesDiagnostic> FindAlone(GesSchemaSource source)
    {
        var findings = new GesSchemaFindings();
        new GesSchemaSet([source], builtin: false, builtinCount: 0) { _isAlone = true }.Link(findings, []);
        return findings.Ordered().ConvertAll(static entry => entry.Diagnostic);
    }

    // Reads and validates GES's own schema sources, such as the built-in schemas of the CLIs, whose names may begin with
    // `Ges` and an uppercase letter. Generated code of such a set calls it, which only GES's own assemblies can.
    internal static GesSchemaSet ParseBuiltin(params GesSchemaSource[] sources)
    {
        if (sources is null) throw new ArgumentNullException(nameof(sources));
        var set = new GesSchemaSet(new List<GesSchemaSource>(sources), builtin: true, builtinCount: sources.Length);
        set.Load();
        return set;
    }

    /// <summary>Reads and validates one source named <c>schema.gess</c>.</summary>
    /// <param name="text">The source text.</param>
    /// <returns>The validated set.</returns>
    /// <exception cref="GesSchemaException">The source has errors, which it lists.</exception>
    public static GesSchemaSet Parse(string text) => Parse(new GesSchemaSource("schema.gess", text));

    /// <summary>Gets the names of the modules the sources name with <c>module</c>, each once, in order of appearance; empty when none
    /// does. A module says where a declaration comes from and changes nothing else (specs/Schemas.md#schema-modules).</summary>
    public GesReadOnlyArray<string> Modules { get; private set; }

    /// <summary>Gets the schemas, messages and message sets, in source order.</summary>
    public GesReadOnlyArray<GesSchema> Schemas { get; private set; }

    /// <summary>
    /// Gets a declaration by its exact name, compared ordinally. Messages and message sets have their own namespace:
    /// <c>:Name</c> selects a schema, <c>Name()</c> a message or message set, and a plain <c>Name</c> whichever of the two
    /// declares it.
    /// </summary>
    /// <param name="name">The name of a schema, message or message set, written <c>Name</c>, <c>:Name</c> or <c>Name()</c>.</param>
    /// <returns>Its description.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">The name is not declared (<c>schema.unknownName</c>), or a plain name declares
    /// both a schema or network and a message or message set (<c>schema.ambiguousName</c>).</exception>
    public GesSchema Schema(string name) => Declaration(name).Public;

    /// <summary>Gets the networks, in source order.</summary>
    public GesReadOnlyArray<GesNetwork> Networks { get; private set; }

    /// <summary>Gets a network by its exact name, compared ordinally.</summary>
    /// <param name="name">The network's name, without the leading <c>:</c>.</param>
    /// <returns>Its description.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">No network has that name (<c>schema.unknownName</c>).</exception>
    public GesNetwork Network(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        return _networks.TryGetValue(name, out var network) ? network
            : throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"Network '{name}' is not declared.");
    }

    /// <summary>Gets the handle types, in source order.</summary>
    public GesReadOnlyArray<GesHandleType> HandleTypes { get; private set; }

    /// <summary>Gets a handle type by its exact name, compared ordinally.</summary>
    /// <param name="name">The handle type's name, with or without the leading <c>@</c>.</param>
    /// <returns>Its description.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">No handle type has that name (<c>schema.unknownName</c>).</exception>
    public GesHandleType HandleType(string name)
    {
        if (name is null) throw new ArgumentNullException(nameof(name));
        var plain = name.StartsWith("@", StringComparison.Ordinal) ? name.Substring(1) : name;
        return _handles.TryGetValue(plain, out var handle) ? handle.Public
            : throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"Handle type '@{plain}' is not declared.");
    }

    /// <summary>Gets the functions and predicates that the <c>extension</c> blocks of all sources declare, in source order. They are
    /// no schemas: <see cref="Schemas"/> does not list them, and no hash or generated code contains them.</summary>
    public GesReadOnlyArray<GesExtensionDeclaration> Extensions { get; private set; }

    // A handle type by its name without `@`, or null.
    internal GesResolvedHandle? FindHandle(string name) => _handles.TryGetValue(name, out var handle) ? handle : null;

    // The name of the source that declares a handle type.
    internal string HandleSourceName(string name) => _handles[name].Scope.SourceName;

    // The one schema of a source that no other schema of it refers to; a recursive schema's reference to itself does not count, nor
    // does an added field, which would make the root depend on other sources.
    internal GesResolvedDeclaration RootSchema(string source)
    {
        var referenced = new HashSet<GesResolvedDeclaration>();
        foreach (var declaration in _ordered)
        {
            if (declaration.Scope.SourceName != source || declaration.Kind != GesSchemaKind.Schema) continue;
            foreach (var field in declaration.Declared)
                foreach (var type in field.Alternatives) CollectReferences(type, declaration, referenced);
        }

        GesResolvedDeclaration? root = null;
        foreach (var declaration in _ordered)
        {
            if (declaration.Scope.SourceName != source || declaration.Kind != GesSchemaKind.Schema || declaration.Abstract || referenced.Contains(declaration)) continue;
            if (root is not null) throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"The schema source '{source}' has more than one root schema.");
            root = declaration;
        }

        return root ?? throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"The schema source '{source}' has no root schema.");
    }

    private static void CollectReferences(GesResolvedType type, GesResolvedDeclaration owner, HashSet<GesResolvedDeclaration> referenced)
    {
        if (type.Reference is { } reference && reference != owner) referenced.Add(reference);
        if (type.Element is { } element)
            foreach (var alternative in element) CollectReferences(alternative, owner, referenced);
    }

    // A root as an API or tool names it: `:Name` is a schema, `Name()` a message or message set and a plain name either,
    // when only one of the two namespaces declares it.
    internal GesResolvedDeclaration Declaration(string root)
    {
        if (root is null) throw new ArgumentNullException(nameof(root));
        if (root.StartsWith(":", StringComparison.Ordinal)) return TypeDeclaration(root.Substring(1));
        if (root.EndsWith("()", StringComparison.Ordinal))
        {
            var name = root.Substring(0, root.Length - 2);
            return _messages.TryGetValue(name, out var message) ? message
                : throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"Message or message set '{name}' is not declared.");
        }

        var found = _declarations.TryGetValue(root, out var declaration);
        if (_messages.TryGetValue(root, out var other))
        {
            // A network shares the namespace of schemas, so it makes the plain name ambiguous too.
            var what = found ? "schema" : _networks.ContainsKey(root) ? "network" : null;
            var sent = other.Kind == GesSchemaKind.Message ? "message" : "message set";
            return what is null ? other : throw new GesSchemaException(Code.AmbiguousName, "", 0, 0, $"'{root}' names a {what} and a {sent}; write ':{root}' or '{root}()'.");
        }

        return found ? declaration! : throw NoSchema(root, root);
    }

    // A schema, as a document header or a `:Name` names it.
    internal GesResolvedDeclaration TypeDeclaration(string name)
        => _declarations.TryGetValue(name, out var declaration) ? declaration : throw NoSchema(":" + name, name);

    // The error of a root, written as `written`, that names no schema: a named union, tag set or network gets the kind it is,
    // which shares the namespace of schemas, and otherwise a message or message set named `:Name` a hint at its spelling.
    private GesSchemaException NoSchema(string written, string name)
        => _externals.ByName.ContainsKey(name) ? new(Code.InvalidExternal, "", 0, 0, $"'{written}' is an external type, not a schema.")
            : new(Code.UnknownName, "", 0, 0, _unionNames.Contains(name) ? $"'{written}' is a named type, not a schema."
            : _tagSetSources.ContainsKey(name) ? $"'{written}' is a tag set, not a schema."
            : _networkSources.ContainsKey(name) ? $"'{written}' is a network, not a schema."
            : _importSets.ContainsKey(name) ? $"'{written}' is a set of imports, not a schema."
            : written.StartsWith(":", StringComparison.Ordinal) && _messages.TryGetValue(name, out var sent)
                ? $"'{written}' is not declared; a {(sent.Kind == GesSchemaKind.Message ? "message" : "message set")} is named without ':', as '{name}' or '{name}()'."
            : $"'{written}' is not declared.");

    // The name of the source that declares a schema, tag set or network, which places its generated code in split output.
    internal string SourceName(string name)
        => _declarations.TryGetValue(name, out var declaration) ? declaration.Scope.SourceName
            : _networkSources.TryGetValue(name, out var network) ? network.SourceName
            : _tagSetSources.TryGetValue(name, out var tagSet) ? tagSet.SourceName : MessageSourceName(name);

    // The module of whatever declares a name of the data namespace, a schema, projection, tag set, named type, network or external type, without
    // `:`; empty when its source names none and null when nothing declares it.
    internal string? TypeModule(string name)
        => _declarations.TryGetValue(name, out var declaration) ? declaration.Scope.Module
            : _networkSources.TryGetValue(name, out var network) ? network.Module
            : _tagSetSources.TryGetValue(name, out var tagSet) ? tagSet.Module
            : _externals.ByName.TryGetValue(name, out var external) ? external.Scope.Module : null;

    // What an import finds under a name of the data namespace: a concrete schema or projection, or the kind of another declaration,
    // which no import brings (specs/Language.md#imports). Both null when nothing declares it or it is an external type.
    internal (GesSchema? Schema, string? OtherKind) ImportableType(string name)
        => _declarations.TryGetValue(name, out var declaration) ? declaration.Abstract ? (null, "an abstract schema") : (declaration.Public, null)
            : (null, _networkSources.ContainsKey(name) ? "a network" : _unionNames.Contains(name) ? "a named type" : _tagSetSources.ContainsKey(name) ? "a tag set" : null);

    // A message or message set by its name without parentheses, or null.
    internal GesSchema? FindMessage(string name) => _messages.TryGetValue(name, out var declaration) ? declaration.Public : null;

    // The name of the source that declares a message or message set.
    internal string MessageSourceName(string name) => _messages[name].Scope.SourceName;

    // Whether a plain name declares both a message or message set and a schema or network, so that a root needs `:` or `()`.
    internal bool NamesBoth(string name) => _messages.ContainsKey(name) && (_declarations.ContainsKey(name) || _networks.ContainsKey(name));

    // A declaration as a root names it: plainly, unless the name is also declared in the other namespace.
    internal string RootName(GesSchema schema)
        => !NamesBoth(schema.Name) ? schema.Name : schema.Kind == GesSchemaKind.Schema ? ":" + schema.Name : schema.Name + "()";

    // The type a named type of one alternative stands for, as its declaration writes it: its `Named` is the named type that
    // declaration names in turn, if any. Null for a named union of several alternatives and for any other name.
    internal GesSchemaType? NamedType(string name)
        => _unionNames.Contains(name) && _namedTypes.Resolved(name) is [var only] ? new GesSchemaType(only) : null;

    private void Load()
    {
        var findings = new GesSchemaFindings();
        var networks = new List<(GesNetwork Network, GesFileScope Scope)>();
        var files = Link(findings, networks);
        // No hash, canonical form or public description of a set with an error.
        findings.Throw();
        Describe(networks);
        foreach (var file in files) file.End();
    }

    // Reads the sources and checks every rule on the resolved declarations. Each part of a declaration is judged on its own, and one that
    // needs a broken part gives no error (specs/Schemas.md#hidden-errors).
    private List<GesFileScope> Link(GesSchemaFindings findings, List<(GesNetwork Network, GesFileScope Scope)> networks)
    {
        var files = new List<GesFileScope>();
        var hidden = new GesHiddenNames();
        if (_isAlone)
            foreach (var missing in (GesMissing[])[GesMissing.Name, GesMissing.Type, GesMissing.HandleType, GesMissing.Message]) hidden.HideAll(missing);
        foreach (var source in _sources)
        {
            var file = new GesFileScope(source, GesSchemaSourceReader.Read(source.Text)) { Index = files.Count, Builtin = files.Count < _builtinCount };
            file.Begin(findings, hidden);
            files.Add(file);
        }

        var modules = new List<string>();
        foreach (var file in files)
            if (file.Module.Length > 0 && !modules.Contains(file.Module)) modules.Add(file.Module);
        Modules = new GesReadOnlyArray<string>(modules);
        var tagSets = new Dictionary<string, GesSchemaDeclarationSyntax>(StringComparer.Ordinal);
        var names = new GesSchemaNames();
        var shared = new Dictionary<string, (GesFileScope Scope, GesSchemaDeclarationSyntax Declaration)>(StringComparer.Ordinal);
        var unions = new GesNamedUnions();
        var importSets = new List<GesImportSet>();
        foreach (var file in files)
        {
            if (file.Index >= _builtinCount) file.CheckModule();
            file.DeclareNames(names, file.Index >= _builtinCount, _declarations, _messages, _ordered, tagSets, _handles, _orderedHandles, shared, unions, _extensions, _externals, _importSets, importSets);
            foreach (var name in tagSets.Keys) _tagSetSources.TryAdd(name, file);
        }

        // Whether every declaration is known, each once, so that what encloses a record can be told.
        var isWhole = !findings.Any && !_isAlone;
        ImportSets = new GesReadOnlyArray<GesImportSet>(importSets);
        CheckIncludedSets();
        foreach (var (name, declaration) in tagSets)
            if (declaration.Kind == GesSchemaDeclarationKind.Union) _unionNames.Add(name);
        foreach (var file in files) file.ShareConstants(names, shared);
        foreach (var file in files) file.ResolveHandles(_declarations);
        unions.ResolveAll(_declarations);
        _namedTypes = unions;
        foreach (var file in files) file.Resolve(_declarations, _messages);
        var additions = new List<GesFieldAddition>();
        if (!_plain)
            foreach (var file in files) file.ResolveExtends(_declarations, additions);
        foreach (var file in files)
        {
            file.ResolveExternals(_declarations);
            file.ResolveExtensions(_declarations);
        }

        var composed = new HashSet<GesResolvedDeclaration>();
        var isCyclic = false;
        foreach (var declaration in _ordered)
            if (declaration.Kind == GesSchemaKind.Schema) Compose(declaration, [], composed, ref isCyclic);
        if (isCyclic) ReportTakingCycles();
        // An id that is a schema has the fields `with` copies too, so its form waits until now.
        foreach (var handle in _orderedHandles)
            if (handle.Syntax.Root.Length == 0 && !handle.IsIdBroken) handle.Scope.ResolveIdForm(handle);
        // Only now, so that neither `with`, a projection nor an id takes an added field.
        foreach (var addition in additions) addition.Scope.AddFields(addition);
        if (_ordered.Exists(declaration => declaration.Syntax.Open)) MarkOpen();
        MarkFailures();
        foreach (var declaration in _ordered)
            foreach (var field in declaration.Fields) field.Scope.CheckBlockUnions(field.Alternatives);
        foreach (var extension in _extensions.Ordered)
        {
            foreach (var argument in extension.Arguments) extension.Scope.CheckBlockUnions(argument.Alternatives);
            extension.Scope.CheckBlockUnions(extension.Result);
        }

        foreach (var external in _externals.Ordered)
        {
            foreach (var field in external.Fields) external.Scope.CheckBlockUnions(field.Alternatives);
            foreach (var constructor in external.Constructors)
                foreach (var argument in constructor) external.Scope.CheckBlockUnions(argument.Alternatives);
        }

        CheckNesting();
        CheckComputed();
        foreach (var declaration in _ordered)
            if (declaration is { IsProjection: true, Source: not null, Syntax.Filter: not null }) declaration.Scope.ResolveFilter(declaration);
        foreach (var file in files) file.ResolveRecordDefaults();
        GesSchemaAnchors.Check(_ordered, isWhole && !_ordered.Exists(declaration => declaration.IsIncomplete));
        var packed = new HashSet<GesResolvedDeclaration>();
        foreach (var declaration in _ordered)
            if (declaration.Packed) GesSchemaBinder.CheckPacked(declaration, packed);
        foreach (var declaration in _ordered)
            if (declaration.Syntax.WireGroup is not null) GesSchemaBinder.CheckEncodable(declaration);
        CheckParameterKinds(files);
        foreach (var file in files) file.ResolveNetworks(_declarations, _messages, networks);
        return files;
    }

    // Two files that one root reaches give a parameter of one name one kind and unit, since binding has one value for both.
    private void CheckParameterKinds(List<GesFileScope> files)
    {
        var known = new Dictionary<string, GesSchemaTypeSyntax>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var (name, type) in file.Parameters)
            {
                if (known.TryAdd(name, type) || known[name].Kind == type.Kind && known[name].Unit == type.Unit) continue;
                foreach (var declaration in _ordered)
                {
                    try { GesSchemaCanonical.Reach(declaration, [], new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer)); }
                    catch (GesSchemaException error) { declaration.Scope.Report(error); }
                }

                return;
            }
    }

    // The public descriptions with their canonical forms and hashes.
    private void Describe(List<(GesNetwork Network, GesFileScope Scope)> networks)
    {
        var handleTypes = new List<GesHandleType>();
        foreach (var handle in _orderedHandles)
        {
            handle.Public = new GesHandleType(handle, _declarations);
            handleTypes.Add(handle.Public);
        }

        HandleTypes = new GesReadOnlyArray<GesHandleType>(handleTypes);
        var schemas = new List<GesSchema>();
        foreach (var declaration in _ordered)
        {
            declaration.Public = new GesSchema(declaration);
            schemas.Add(declaration.Public);
        }

        foreach (var schema in schemas) schema.Complete();
        foreach (var handleType in handleTypes)
        {
            handleType.CompleteLinkHash();
            if (handleType.IsKeyed && handleType.LivesWithRoot) handleType.Root!.RuledTypes.Add(handleType.Name);
            if (handleType.IsAttached) handleType.Root!.AttachedTypes.Add(handleType.Name);
            if (handleType.IsLease) handleType.Root!.LeaseTypeName = handleType.Name;
        }

        Schemas = new GesReadOnlyArray<GesSchema>(schemas);
        Extensions = new GesReadOnlyArray<GesExtensionDeclaration>(_extensions.Ordered.ConvertAll(extension => new GesExtensionDeclaration(extension)));
        ExternalTypes = new GesReadOnlyArray<GesExternalDeclaration>(_externals.Ordered.ConvertAll(external => external.Public = new GesExternalDeclaration(external)));
        foreach (var (network, file) in networks)
        {
            _networkSources.Add(network.Name, file);
            _networks.Add(network.Name, network);
        }

        Networks = new GesReadOnlyArray<GesNetwork>(networks.ConvertAll(network => network.Network));
    }

    // Composes the schemas a schema takes before it, so that it copies their complete fields. One that takes itself that way takes nothing
    // where the cycle closes, and any member of the cycle may have any field.
    private void Compose(GesResolvedDeclaration declaration, List<GesResolvedDeclaration> path, HashSet<GesResolvedDeclaration> composed, ref bool isCyclic)
    {
        if (composed.Contains(declaration)) return;
        path.Add(declaration);
        if (declaration.IsProjection)
        {
            var source = declaration.Scope.ProjectionSource(declaration);
            if (source is not null && path.Contains(source)) (source, isCyclic) = (null, true);
            if (source is not null) Compose(source, path, composed, ref isCyclic);
            path.RemoveAt(path.Count - 1);
            declaration.Source = source;
            declaration.Scope.ComposeProjection(declaration);
            composed.Add(declaration);
            return;
        }

        var withs = declaration.Syntax.Withs;
        var taken = withs.Length > 0 ? new GesResolvedDeclaration?[withs.Length] : [];
        for (var index = 0; index < withs.Length; index++)
        {
            var source = declaration.Scope.TakenSchema(withs[index]);
            if (source is not null && path.Contains(source)) (source, isCyclic) = (null, true);
            if (source is not null) Compose(source, path, composed, ref isCyclic);
            taken[index] = source;
        }

        path.RemoveAt(path.Count - 1);
        declaration.Scope.Compose(declaration, taken);
        composed.Add(declaration);
    }

    // One error for each group of schemas and projections that take each other's fields, at the first of them.
    private void ReportTakingCycles()
    {
        var groups = GesSchemaCycles.Groups(_ordered, declaration => Sources(declaration).ConvertAll(source => source.Schema));
        foreach (var declaration in _ordered)
        {
            if (!groups.TryGetValue(declaration, out var group)) continue;
            declaration.AddAnyPossible();
            if (group[0] != declaration) continue;
            var (source, offset) = Sources(declaration).Find(source => group.Contains(source.Schema));
            declaration.Scope.Report(declaration.IsProjection
                ? declaration.Scope.Error(Code.InvalidProjection, offset, $"'{declaration.Name}' projects ':{source.Name}', which projects it in turn.")
                : declaration.Scope.Error(Code.Cycle, offset, $"'{declaration.Name}' takes the fields of '{source.Name}', which takes its own."));
        }

        List<(GesResolvedDeclaration Schema, int Offset)> Sources(GesResolvedDeclaration declaration)
        {
            var sources = new List<(GesResolvedDeclaration, int)>();
            if (declaration.IsProjection) Add(declaration.Syntax.State, declaration.Syntax.StateOffset);
            else
                foreach (var with in declaration.Syntax.Withs) Add(with.Name, with.Offset);
            return sources;

            void Add(string name, int offset)
            {
                if (_declarations.TryGetValue(name, out var source) && source.Kind == GesSchemaKind.Schema) sources.Add((source, offset));
            }
        }
    }

    // Checks the expressions of all computed fields once every schema is composed, so that they read the computed fields of
    // another schema whatever the order of declarations and files. Within a schema a computed field reads only those before
    // it, so one needs itself only through a recursive List, whose elements hold the same field. An integer field is proven
    // once those it reads are. A field that reads a broken one is broken without an error of its own.
    private void CheckComputed()
    {
        var reads = new Dictionary<GesResolvedComputed, List<(GesResolvedComputed Field, int Offset)>>();
        var errors = new Dictionary<GesResolvedComputed, GesSchemaException>();
        foreach (var declaration in _ordered) GesFileScope.CheckComputed(declaration, reads, errors);
        // The fields in the order of their needs, and whether one needs itself.
        var sorted = new List<GesResolvedComputed>();
        var isCyclic = false;
        var finished = new Dictionary<GesResolvedComputed, bool>();
        var open = new Stack<(GesResolvedComputed Field, int Next)>();
        foreach (var declaration in _ordered)
            foreach (var field in declaration.Computed)
            {
                if (!finished.TryAdd(field, false)) continue;
                open.Push((field, 0));
                while (open.Count > 0)
                {
                    var (current, next) = open.Pop();
                    var needed = reads[current];
                    if (next == needed.Count)
                    {
                        finished[current] = true;
                        sorted.Add(current);
                        continue;
                    }

                    open.Push((current, next + 1));
                    var read = needed[next].Field;
                    if (finished.TryAdd(read, false)) open.Push((read, 0));
                    else isCyclic |= !finished[read];
                }
            }

        if (isCyclic)
        {
            var all = new List<GesResolvedComputed>();
            foreach (var declaration in _ordered) all.AddRange(declaration.Computed);
            var groups = GesSchemaCycles.Groups(all, field => reads[field].ConvertAll(read => read.Field));
            foreach (var field in all)
            {
                if (!groups.TryGetValue(field, out var group)) continue;
                field.IsBroken = true;
                if (group[0] != field) continue;
                var (read, offset) = reads[field].Find(read => group.Contains(read.Field));
                field.Scope.Report(field.Scope.Error(Code.Cycle, offset, $"'{read.Name}' needs itself through the elements of a recursive List."));
            }
        }

        foreach (var field in sorted)
        {
            if (field.IsBroken) continue;
            errors.TryGetValue(field, out var error);
            if (reads[field].Exists(read => read.Field.IsBroken)) field.IsBroken = true;
            else if (error is not null)
            {
                field.IsBroken = true;
                field.Scope.Report(error);
            }
            else if (field.Integer)
            {
                try { field.Scope.CheckWhole(field); }
                catch (GesSchemaException unproven)
                {
                    field.IsBroken = true;
                    field.Scope.Report(unproven);
                }
            }
        }
    }

    // Reference cycles and too deep nesting. Only a set with one of them takes the longer way, which finds where to report it.
    private void CheckNesting()
    {
        var visited = new Dictionary<GesResolvedDeclaration, int>();
        var path = new List<GesResolvedDeclaration>();
        if (_ordered.TrueForAll(declaration => Nests(declaration, path, visited))) return;
        ReportHoldingCycles(withAdded: false);
        ReportHoldingCycles(withAdded: true);
        visited.Clear();
        path.Clear();
        var reported = new HashSet<GesResolvedDeclaration>();
        foreach (var declaration in _ordered)
            if (declaration.Kind == GesSchemaKind.Schema) CutNesting(declaration, path, [], visited, reported);
    }

    // Whether a schema holds no schema twice in a row and nests none too deep. A declaration already finished at this depth or deeper is
    // sound, so the check stays polynomial however often schemas refer to each other.
    private static bool Nests(GesResolvedDeclaration declaration, List<GesResolvedDeclaration> path, Dictionary<GesResolvedDeclaration, int> visited)
    {
        if (declaration.Kind != GesSchemaKind.Schema) return true;
        if (path.Count >= MaximumNesting || path.Contains(declaration)) return false;
        if (visited.TryGetValue(declaration, out var depth) && depth >= path.Count) return true;
        visited[declaration] = path.Count;
        path.Add(declaration);
        foreach (var field in declaration.Fields)
            foreach (var type in field.Alternatives)
                if (!Nests(type, declaration, path, visited)) return false;
        path.RemoveAt(path.Count - 1);
        return true;
    }

    private static bool Nests(GesResolvedType type, GesResolvedDeclaration holder, List<GesResolvedDeclaration> path, Dictionary<GesResolvedDeclaration, int> visited)
    {
        if (type.Reference is { } reference && !Nests(reference, path, visited)) return false;
        // A List with depth in the schema it holds is a limited recursion; where `with` copies it into another schema, it is
        // an ordinary List of the declaring schema.
        if (type.Element is not { } element || type.Recursion == holder) return true;
        foreach (var alternative in element)
            if (!Nests(alternative, holder, path, visited)) return false;
        return true;
    }

    // The schemas a field of `holder` holds, in the order of its type.
    private static List<GesResolvedDeclaration> Held(GesResolvedField field, GesResolvedDeclaration holder)
    {
        var held = new List<GesResolvedDeclaration>();
        foreach (var type in field.Alternatives) Add(type);
        return held;

        void Add(GesResolvedType type)
        {
            if (type.Reference is { } reference) held.Add(reference);
            if (type.Element is not { } element || type.Recursion == holder) return;
            foreach (var alternative in element) Add(alternative);
        }
    }

    // One error for each group of schemas that hold each other, at the first of them, or for a group that only added fields close at the first
    // such field. Each field that leads on in the group is cut, so that no later rule goes round.
    private void ReportHoldingCycles(bool withAdded)
    {
        var groups = GesSchemaCycles.Groups(_ordered.FindAll(declaration => declaration.Kind == GesSchemaKind.Schema), declaration =>
        {
            var held = new List<GesResolvedDeclaration>();
            foreach (var field in withAdded ? declaration.Fields : declaration.Declared) held.AddRange(Held(field, declaration));
            return held;
        });
        var reported = new HashSet<List<GesResolvedDeclaration>>();
        foreach (var declaration in _ordered)
        {
            if (!groups.TryGetValue(declaration, out var group)) continue;
            foreach (var field in withAdded ? declaration.Added.ToArray() : declaration.Declared)
            {
                if (!Held(field, declaration).Exists(group.Contains)) continue;
                if (reported.Add(group))
                    field.Scope.Report(withAdded ? field.Scope.Error(Code.Cycle, field.Offset, $"The added field '{field.Name}' leads back to ':{field.AddedTo}'.")
                        : declaration.Scope.Error(Code.Cycle, declaration.Offset, $"Schema '{declaration.Name}' refers to itself."));
                declaration.RemoveField(field);
            }
        }
    }

    // Too deep nesting, one error for each chain where it passes the limit: a schema of a chain already reported gives no other. The field
    // that passes the limit is cut, so that no later rule goes deeper.
    private static void CutNesting(GesResolvedDeclaration declaration, List<GesResolvedDeclaration> path, List<GesResolvedField> fields, Dictionary<GesResolvedDeclaration, int> visited,
        HashSet<GesResolvedDeclaration> reported)
    {
        if (visited.TryGetValue(declaration, out var depth) && depth >= path.Count) return;
        visited[declaration] = path.Count;
        path.Add(declaration);
        foreach (var field in declaration.Fields)
        {
            fields.Add(field);
            foreach (var next in Held(field, declaration))
            {
                if (path.Count < MaximumNesting)
                {
                    CutNesting(next, path, fields, visited, reported);
                    continue;
                }

                if (!reported.Contains(next) && !path.Exists(reported.Contains))
                    next.Scope.Report(fields.Find(passed => passed.AddedBy is not null) is { } deep
                        ? deep.Scope.Error(Code.Cycle, deep.Offset, $"With the added field '{deep.Name}', ':{path[0].Name}' nests schemas more than {MaximumNesting} levels deep.")
                        : next.Scope.Error(Code.Cycle, next.Offset, $"Schema '{next.Name}' is nested more than {MaximumNesting} levels deep."));
                reported.UnionWith(path);
                reported.Add(next);
                declaration.RemoveField(field);
                break;
            }

            fields.RemoveAt(fields.Count - 1);
        }

        path.RemoveAt(path.Count - 1);
    }
}

/// <summary>A bound, step or delta range after constants are replaced: a number or a parameter.</summary>
internal sealed class GesResolvedValue
{
    internal GesSchemaDecimal Value { get; init; }

    internal string Parameter { get; init; } = "";

    internal int Offset { get; init; }

    internal bool IsParameter => Parameter.Length > 0;
}

/// <summary>A constant of a schema: its kind, Number, Percentage or Quantity, its unit and its exact value.</summary>
internal sealed class GesResolvedLet
{
    internal string Name { get; init; } = "";

    internal GesSchemaTypeKind Kind { get; init; }

    internal GesQuantityUnit Unit { get; init; }

    internal GesSchemaDecimal Value { get; init; }

    // A whole unitless value within Int64; any other is a binary64 in base units.
    internal bool Integer { get; set; }

    internal int Offset { get; init; }
}

internal sealed class GesResolvedConstraints
{
    internal bool Integer { get; init; }

    internal bool Wrapping { get; init; }

    internal GesResolvedValue? Lower { get; init; }

    internal GesResolvedValue? Upper { get; init; }

    internal GesResolvedValue? Step { get; init; }

    internal GesResolvedValue? Delta { get; init; }

    internal bool IsEmpty => !Integer && Lower is null && Step is null && Delta is null;
}

internal sealed class GesResolvedAxis
{
    // x, y, z, or the radius of a Disc.
    internal string Axis { get; init; } = "";

    // The order of the axes in a block: x, y, z, then the radius.
    internal static int Order(string axis) => axis switch { "x" => 0, "y" => 1, "z" => 2, _ => 3 };

    internal GesResolvedConstraints Constraints { get; init; } = new();
}

internal sealed class GesResolvedType
{
    internal GesSchemaTypeKind Kind { get; init; }

    internal GesQuantityUnit Unit { get; init; }

    // Whether the word `unit` stands in place of the unit, in an extension or external declaration.
    internal bool FreeUnit { get; init; }

    internal string[]? Tags { get; init; }

    internal long? Max { get; init; }

    // Whether a Text was written `untrimmed` (specs/Schemas.md#untrimmed-text).
    internal bool Untrimmed { get; init; }

    // Whether a List was written `exactly n`: it always holds Max elements (specs/Schemas.md#fixed-lists).
    internal bool Exact { get; init; }

    // The form of an id of several values, which this Text holds the canonical text of; null for any other type.
    internal GesIdForm? IdForm { get; init; }

    internal GesResolvedType[]? Element { get; init; }

    // The `depth` of a List whose element is the schema that declares it: how many records of it nest; 0 without one.
    internal int Depth { get; init; }

    // The schema a List with depth holds itself through: its element, alone or as the one schema alternative of a union.
    internal GesResolvedDeclaration? Recursion => Depth > 0 ? Array.Find(Element!, alternative => alternative.Kind == GesSchemaTypeKind.Reference)?.Reference : null;

    internal GesResolvedConstraints Constraints { get; init; } = new();

    // The parts a `:Duration` holds; a date and time type's bounds are counts (specs/Schemas.md#date-and-time).
    internal GesSchemaDurationForm DurationForm { get; init; }

    internal GesResolvedAxis[]? Axes { get; init; }

    internal GesResolvedDeclaration? Reference { get; set; }

    // The type of a failure's details, one Reference, which checks and conversions go through as through the element of a List;
    // null for any other type and for a failure without details.
    internal GesResolvedType[]? Details { get; init; }

    // Whether a value of the type can hold a Record of an open schema.
    internal bool ReachesOpen => Reference?.ReachesOpen == true || (Element is not null && Array.Exists(Element, type => type.ReachesOpen));

    // Whether a value of the type can hold a failure, itself or at any depth.
    internal bool ReachesFailure => Kind == GesSchemaTypeKind.Failure || Reference?.ReachesFailure == true || (Element is not null && Array.Exists(Element, type => type.ReachesFailure));

    // The handle type of a handle, or the key type of a handle Map.
    internal GesResolvedHandle? Handle { get; init; }

    // A handle written `@Name~`, which carries its version.
    internal bool Versioned { get; init; }

    // The projection of a handle written `@Name(:P)`, which it reads; null without one.
    internal GesResolvedDeclaration? Projection { get; init; }

    // The filtered projection of a handle written `@Name in :P`, whose rule the entry it names passes and which only reading a
    // store checks (GesSchemaDocumentEntries.cs); null without one. `When` may restrict it to some records.
    internal GesResolvedDeclaration? Within { get; init; }

    internal string ReferenceName { get; init; } = "";

    // The external type that a type of kind External names.
    internal GesResolvedExternal? External { get; init; }

    // The named tag set a Tag takes its members from, or empty.
    internal string TagSet { get; init; } = "";

    // The label of a union alternative, or empty.
    internal string Label { get; set; } = "";

    // The named union of a field, List element or Map value that is that union written by name, on each of its alternatives;
    // empty for a union written in place or one a named union is flattened into.
    internal string Union { get; set; } = "";

    // The named type of one alternative this type was written as, the outermost name where one names another; empty for a
    // type written in place.
    internal string Named { get; set; } = "";

    // The kind of type a `:Type` holds, and the handle type, schema or named type of `:Type of @Name` or `:Type of :Name`.
    internal GesSchemaTypeBound Bound { get; init; }

    internal GesResolvedHandle? BoundHandle { get; init; }

    internal GesResolvedDeclaration? BoundSchema { get; init; }

    internal string BoundNamed { get; init; } = "";

    // The anchor of a dependent field (specs/Schemas.md#dependent-fields) and where its name stands.
    internal GesSchemaAnchorKind Anchor { get; init; }

    internal string AnchorName { get; init; } = "";

    internal int AnchorOffset { get; init; }

    internal string[] Roots { get; init; } = [];

    internal int[] RootOffsets { get; init; } = [];

    internal bool Relative { get; init; }

    internal string RelativeTo { get; init; } = "";

    internal int RelativeToOffset { get; init; }

    // The enclosing field of `relative to enclosing g`; empty for plain `relative`, which continues the field's own name.
    internal string Enclosing { get; init; } = "";

    internal int EnclosingOffset { get; init; }

    // The Tag field of `relative to enclosing g or t (...)` and where it stands, with the type each listed tag starts a
    // path at; empty without the clause.
    internal string EnclosingTag { get; init; } = "";

    internal int EnclosingTagOffset { get; init; }

    internal GesResolvedTagStart[] TagStarts { get; init; } = [];

    // The written clause these pairs come from, shared by every use of a named type, or null without the clause.
    internal GesTagClause? TagClause { get; init; }

    // Whether `or first` follows the anchor, so that a value left out stands for the first name, and the closed Tag field t of
    // the own record that `when t (#a, ...)` reads with the tags that make the anchor apply; empty without the clause.
    internal bool OrFirst { get; init; }

    internal string When { get; init; } = "";

    internal int WhenOffset { get; init; }

    internal GesSchemaWhenTagSyntax[] WhenTags { get; init; } = [];

    // The List in the entry that the anchor's handle names, of `name in h.l` and `covering h.l by ...`, which only reading a
    // store checks (GesSchemaDocumentEntries.cs); null for an anchor of the own entry.
    internal GesSchemaEntryListSyntax? EntryList { get; init; }

    // Whether a field left out still has something to check: `or first`, and a List that covers names of another entry.
    internal bool ReadsAbsence => OrFirst || Anchor == GesSchemaAnchorKind.Covering && EntryList is not null;

    // Whether a bare word may stand for a Text or Tag: it names something in the own entry.
    internal bool TakesName => Anchor != GesSchemaAnchorKind.None && EntryList is null;

    // Whether the anchor is checked only after the unions around the value have chosen: `or first` and `when` never choose.
    internal bool ChecksLater => OrFirst || When.Length > 0;

    internal int Offset { get; init; }
}

// The identity of one written enclosing tag clause: the schema check collects, over every record that can enclose a field
// of it, which listed tags their Tag t can hold (specs/Schemas.md#dependent-fields).
internal sealed class GesTagClause
{
}

// One `#tag: :Type` pair of an enclosing tag clause: the tag, where it stands, the type as resolved and the record a path
// starts in, the type's schema or the element schema of its List.
internal sealed class GesResolvedTagStart
{
    internal string Tag { get; init; } = "";

    internal int Offset { get; init; }

    internal GesResolvedType Type { get; init; } = null!;

    internal GesResolvedDeclaration Start { get; init; } = null!;
}

internal sealed class GesResolvedField
{
    internal string Name { get; init; } = "";

    internal bool Unlabeled { get; init; }

    // Whether a dependent field names this field as its roots, so a document gives each entry a distinct name.
    internal bool IsRootList { get; set; }

    internal GesResolvedType[] Alternatives { get; init; } = [];

    internal GesSchemaFieldMarker Marker { get; init; }

    // The part of a block the field fills and where its marker stands (specs/Schemas.md#block-forms); a projection takes none.
    internal GesSchemaBlockPart Block { get; init; }

    internal int BlockOffset { get; init; }

    internal GesResolvedDefault? Default { get; set; }

    // Whether the field has a default that is wrong, so that none of its rules can be told.
    internal bool IsDefaultBroken { get; set; }

    internal int Offset { get; init; }

    // The file that declares the field, whose constants, parameters and positions it uses, also where `with` takes it.
    internal GesFileScope Scope { get; init; } = null!;

    // The place of the `extend schema` block that adds the field, and the name of the schema it adds it to; null and empty for a
    // field its schema declares or takes (specs/Schemas.md#added-fields).
    internal GesSourceLocation? AddedBy { get; init; }

    // Where that block starts in its source.
    internal int AddedAt { get; init; }

    internal string AddedTo { get; init; } = "";
}

// The fields of one `extend schema :Name with { ... }` block, resolved in its file, and the schema they are added to once every schema
// has its own fields.
internal sealed class GesFieldAddition
{
    internal GesResolvedDeclaration Target { get; init; } = null!;

    internal GesResolvedField[] Fields { get; init; } = [];

    internal GesFileScope Scope { get; init; } = null!;
}

/// <summary>The default of a field: an exact number in base units, a Boolean, a tag, the name of a sibling field, a record
/// literal, or the empty Map or List.</summary>
internal sealed class GesResolvedDefault
{
    internal GesSchemaDefaultKind Kind { get; init; }

    // The fields a record literal names, which every copy of the field taken with `with` shares.
    internal GesResolvedRecord? Record { get; init; }

    internal GesResolvedRecordEntry[] Entries => Record?.Entries ?? [];

    internal GesSchemaDecimal Value { get; init; }

    internal bool Boolean { get; init; }

    // The tag without '#', the sibling field, or the text of a text literal; for a date and time field its canonical text.
    internal string Name { get; init; } = "";

    // The date and time type a text default of such a field holds, whose value it is; null for every other default.
    internal GesSchemaTypeKind? Temporal { get; init; }

    internal int Offset { get; init; }
}

// The named fields of a record literal in the field order of its schema, filled once every schema is composed and immutable
// after loading.
internal sealed class GesResolvedRecord
{
    internal GesResolvedRecordEntry[] Entries { get; set; } = [];

    // What the Runtime makes of the entries, once, when it first reads the literal (GesSchemaValues.RecordDefault).
    internal object? Value;
}

// A field a record literal names, with its default-like value: a number, a Boolean, a tag, a text, or again a record literal.
internal sealed class GesResolvedRecordEntry
{
    internal GesResolvedField Field { get; init; } = null!;

    internal GesResolvedDefault Value { get; init; } = null!;
}

internal sealed class GesResolvedDeclaration
{
    internal GesSchemaKind Kind { get; init; }

    internal string Name { get; init; } = "";

    internal int Offset { get; init; }

    internal GesFileScope Scope { get; init; } = null!;

    internal GesSchemaDeclarationSyntax Syntax { get; init; } = null!;

    // The fields a value or document may hold: the declared ones, then those that `extend schema` blocks add, in source order.
    internal GesResolvedField[] Fields
    {
        get => _fields;
        set
        {
            _fields = value;
            var order = new int[value.Length];
            var names = new string[value.Length];
            for (var index = 0; index < order.Length; index++)
            {
                order[index] = index;
                names[index] = value[index].Name;
            }

            Array.Sort(names, order, GesText.ScalarComparer);
            CanonicalFieldOrder = order;
            _positions = null;
        }
    }

    private GesResolvedField[] _fields = [];

    // The names an open schema declares, its computed fields included; null for any other. Every other field of its values is an added one.
    internal HashSet<string>? OpenNames { get; set; }

    // Whether the schema is open or holds an open one at any depth.
    internal bool ReachesOpen { get; set; }

    // Whether a value of the schema can hold a failure at any depth.
    internal bool ReachesFailure { get; set; }

    // The fields the schema itself declares or takes, without the added ones. A name written in a schema source means one of these,
    // and the canonical form and hash cover only them, so an added field changes neither (specs/Schemas.md#added-fields).
    internal GesResolvedField[] Declared => _declared ?? _fields;

    // The added fields, in source order.
    internal ReadOnlySpan<GesResolvedField> Added => _fields.AsSpan(Declared.Length);

    private GesResolvedField[]? _declared;

    // Where the fields and the computed fields of a name stand, of a schema with very many of them alone: the checks that look each
    // other field up would compare every pair. Made before those checks and only read later, as threads share the set.
    private (Dictionary<string, int> Declared, Dictionary<string, int> Computed)? _positions;

    internal void IndexNames()
    {
        if (_positions is not null || Declared.Length + Computed.Length < 256) return;
        var (declared, computed) = (new Dictionary<string, int>(StringComparer.Ordinal), new Dictionary<string, int>(StringComparer.Ordinal));
        for (var index = 0; index < Declared.Length; index++) declared.TryAdd(Declared[index].Name, index);
        for (var index = 0; index < Computed.Length; index++) computed.TryAdd(Computed[index].Name, index);
        _positions = (declared, computed);
    }

    // The declared field of a name, or null.
    internal GesResolvedField? FindDeclared(string name)
    {
        if (_positions is { } positions) return positions.Declared.TryGetValue(name, out var index) ? Declared[index] : null;
        return Array.Find(Declared, field => field.Name == name);
    }

    // The position of the computed field of a name, or -1.
    internal int IndexOfComputed(string name)
    {
        if (_positions is { } positions) return positions.Computed.TryGetValue(name, out var index) ? index : -1;
        return Array.FindIndex(Computed, field => field.Name == name);
    }

    // What a broken part of an incomplete declaration may declare: names, or any (specs/Schemas.md#hidden-errors).
    private HashSet<string>? _possible;
    private bool _mayHaveAny;

    internal bool IsIncomplete { get; private set; }

    internal bool MayHave(string name) => _mayHaveAny || _possible?.Contains(name) == true;

    // Something of it is missing, with its name where that is known.
    internal void AddPossible(string? name)
    {
        IsIncomplete = true;
        if (name is not null) (_possible ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
    }

    internal void AddAnyPossible() => IsIncomplete = _mayHaveAny = true;

    // What a schema it takes fields from may have, without the names it leaves out.
    internal void AddPossible(GesResolvedDeclaration source, string[] without)
    {
        if (!source.IsIncomplete) return;
        AddPossible(null);
        _mayHaveAny |= source._mayHaveAny;
        foreach (var name in source._possible ?? [])
            if (Array.IndexOf(without, name) < 0) AddPossible(name);
    }

    // Takes out a field that turned out to be broken.
    internal void RemoveField(GesResolvedField field)
    {
        AddPossible(field.Name);
        if (IsProjection && Array.IndexOf(_fields, field) is var index and >= 0 && index < Paths.Length) Paths = Array.FindAll(Paths, path => path != Paths[index]);
        if (_declared is not null) _declared = Array.FindAll(_declared, other => other != field);
        Fields = Array.FindAll(_fields, other => other != field);
    }

    // The names of the declared fields in canonical order, whose positions the field operands of transaction verbs are.
    internal string[] DeclaredNames()
    {
        var names = Array.ConvertAll(Declared, field => field.Name);
        Array.Sort(names, GesText.ScalarComparer);
        return names;
    }

    internal void Add(GesResolvedField[] fields)
    {
        var declared = Declared;
        Fields = [.. _fields, .. fields];
        _declared = declared;
    }

    // The indexes of the fields in the canonical order of a Record's keys, by Unicode scalars; the content hash writes them so.
    internal int[] CanonicalFieldOrder { get; private set; } = [];

    internal GesResolvedLet[] Lets { get; set; } = [];

    // The schemas it takes with `with`, in declared order, each with its `with`.
    internal (GesResolvedDeclaration Schema, GesSchemaWithSyntax With)[] Takes { get; set; } = [];

    internal bool Abstract => Syntax.Abstract;

    // A packed schema's machine word: the declared width or the smallest of 8, 16, 32 and 64 that holds its bits.
    internal bool Packed => Syntax.Packed;

    internal int PackedBits { get; set; }

    internal int PackedWidth { get; set; }

    internal string[] Tags { get; init; } = [];

    internal GesResolvedDeclaration[] Members { get; set; } = [];

    // The head words of a schema with a block form, the tags of its `block word` field; null without one.
    internal string[]? HeadWords { get; set; }

    // The anchors of dependent fields that neither it nor the records it reaches hold, for an enclosing record or the root
    // check (specs/Schemas.md#dependent-fields).
    internal List<GesAnchorNeed> OpenAnchors { get; set; } = [];

    // The fields written `computed by`, own and taken, in the order their expressions may read each other.
    internal GesResolvedComputed[] Computed { get; set; } = [];

    // A projection's source and, per taken field, the source fields along its path, from the source's root.
    internal bool IsProjection => Syntax.Kind == GesSchemaDeclarationKind.Projection;

    internal GesResolvedDeclaration? Source { get; set; }

    internal GesResolvedField[][] Paths { get; set; } = [];

    // The checked rule of a filtered projection over its source's fields, a Boolean; null without `where`.
    internal GesResolvedComputed? Filter { get; set; }

    // Whether this projection or a projection it selects from has a rule.
    internal bool IsFiltered => Filter is not null || Source?.IsFiltered == true;

    // Whether this schema is a projection that narrows the other: the other is its source or a schema its source narrows.
    internal bool Narrows(GesResolvedDeclaration other)
    {
        if (!IsSourceKnown) throw GesSchemaException.Hidden();
        for (var source = Source; source is not null; source = source.Source)
            if (source == other) return true;
        return false;
    }

    // Whether no source on the way to the schema at its end is broken.
    private bool IsSourceKnown => !IsProjection || Source?.IsSourceKnown == true;

    // The public description, which exists once all declarations are resolved.
    internal GesSchema Public { get; set; } = null!;
}

// The named unions of a set in declared order, each resolved once in the file that declares it: on its first use, or after
// the handle types for one that nothing uses. A union that holds itself through others is a cycle.
internal sealed class GesNamedUnions
{
    private readonly List<(GesSchemaDeclarationSyntax Syntax, GesFileScope Scope)> _declared = [];

    // The first declaration of each name, and its alternatives once it is resolved: null for a broken one.
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesResolvedType[]?> _resolved = new(StringComparer.Ordinal);

    // The names being resolved, and whether one of them led back to itself.
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private bool _isCyclic;

    internal void Declare(GesSchemaDeclarationSyntax syntax, GesFileScope scope)
    {
        _byName.TryAdd(syntax.Name, _declared.Count);
        _declared.Add((syntax, scope));
    }

    internal GesResolvedType[] Resolve(string name, Dictionary<string, GesResolvedDeclaration> all)
    {
        if (!_resolved.TryGetValue(name, out var types) && !(_isCyclic |= _open.Contains(name))) types = ResolveFirst(_byName[name], all);
        return types ?? throw GesSchemaException.Hidden();
    }

    private GesResolvedType[]? ResolveFirst(int index, Dictionary<string, GesResolvedDeclaration> all)
    {
        var (syntax, scope) = _declared[index];
        _open.Add(syntax.Name);
        var types = _resolved[syntax.Name] = Resolve(syntax, scope, all);
        _open.Remove(syntax.Name);
        return types;
    }

    private static GesResolvedType[]? Resolve(GesSchemaDeclarationSyntax syntax, GesFileScope scope, Dictionary<string, GesResolvedDeclaration> all)
    {
        try
        {
            var types = scope.ResolveNamedUnion(syntax, all);
            return syntax.IsIncomplete ? null : types;
        }
        catch (GesSchemaException error)
        {
            scope.Report(error);
            return null;
        }
    }

    // The alternatives of a union already resolved.
    internal GesResolvedType[] Resolved(string name) => _resolved[name]!;

    internal void ResolveAll(Dictionary<string, GesResolvedDeclaration> all)
    {
        for (var index = 0; index < _declared.Count; index++)
        {
            var (syntax, scope) = _declared[index];
            if (_byName[syntax.Name] != index) Resolve(syntax, scope, all);
            else if (!_resolved.ContainsKey(syntax.Name)) ResolveFirst(index, all);
        }

        if (_isCyclic) ReportCycles();
    }

    // One error for each group of unions that hold each other, at the first of them where its alternative leads on in the group.
    private void ReportCycles()
    {
        var unions = _declared.ConvertAll(declared => declared.Syntax);
        var groups = GesSchemaCycles.Groups(unions, union => Names(union).ConvertAll(name => name.Union));
        foreach (var (syntax, scope) in _declared)
        {
            if (!groups.TryGetValue(syntax, out var group) || group[0] != syntax) continue;
            var offset = Names(syntax).Find(name => group.Contains(name.Union)).Offset;
            scope.Report(scope.Error(Code.Cycle, offset, $"The named type ':{syntax.Name}' holds itself."));
        }

        List<(GesSchemaDeclarationSyntax Union, int Offset)> Names(GesSchemaDeclarationSyntax union)
        {
            var names = new List<(GesSchemaDeclarationSyntax, int)>();
            foreach (var type in union.Union) Add(type);
            return names;

            void Add(GesSchemaTypeSyntax type)
            {
                if (type.Kind == GesSchemaTypeKind.Reference && _byName.TryGetValue(type.Name, out var index)) names.Add((_declared[index].Syntax, type.Offset));
                foreach (var element in type.Element ?? []) Add(element);
                foreach (var start in type.TagStarts) Add(start.Type);
            }
        }
    }
}

/// <summary>One source: its constants and parameters, which only its own declarations see.</summary>
internal sealed partial class GesFileScope
{
    private readonly GesSchemaSource _source;
    private readonly GesSchemaSourceSyntax _syntax;
    // The constants this source sees: its own and, once the set is declared, the shared constants of the other sources.
    private readonly Dictionary<string, GesSchemaValueSyntax> _constants = new(StringComparer.Ordinal);
    private readonly List<GesResolvedDeclaration> _own = [];
    // The named tag sets and unions of the set, by name.
    private Dictionary<string, GesSchemaDeclarationSyntax> _tagSets = new(StringComparer.Ordinal);
    private GesNamedUnions _unions = new();
    private readonly List<GesSchemaDeclarationSyntax> _networks = [];
    private readonly List<GesResolvedHandle> _ownHandles = [];
    private Dictionary<string, GesResolvedHandle> _handles = new(StringComparer.Ordinal);

    // The schemas and the messages and message sets of the whole set, which document checking looks names up in.
    private Dictionary<string, GesResolvedDeclaration> _all = new(StringComparer.Ordinal);
    private Dictionary<string, GesResolvedDeclaration> _messages = new(StringComparer.Ordinal);

    // The lets of the schema being resolved, which its fields can name; none while a named union is resolved.
    private Dictionary<string, GesResolvedLet> _lets = new(StringComparer.Ordinal);

    // Whether a named union is being resolved, whose values name no let or parameter.
    private bool _inNamedUnion;

    // Record literals of fields, resolved once every schema is composed, since they name the fields of another schema.
    private readonly List<(GesResolvedRecord Record, GesResolvedDeclaration Schema, GesSchemaDefaultSyntax Syntax)> _records = [];

    internal GesFileScope(GesSchemaSource source, GesSchemaSourceSyntax syntax)
    {
        _source = source;
        _syntax = syntax;
    }

    internal Dictionary<string, GesSchemaTypeSyntax> Parameters { get; } = new(StringComparer.Ordinal);

    internal string SourceName => _source.Name;

    // The module the source names, or empty.
    internal string Module => _syntax.Module;

    internal GesSchemaException Error(string code, int offset, string message, GesSourceLocation? other = null)
    {
        var (line, column) = Place(offset);
        // An error about a whole declaration reaches through its name, any other over the token it stands at.
        var end = offset == _syntax.ModuleOffset && Module.Length > 0 ? _syntax.ModuleEnd : DeclarationAt(offset)?.NameEnd ?? GesSchemaPlaces.TokenEnd(_syntax.Text, offset);
        return new GesSchemaException(code, _source.Name, line, column, message, other, Place(end)) { SourceIndex = Index };
    }

    // Where a declaration of this source starts, as the other location of a conflict.
    internal GesSourceLocation Location(int offset)
    {
        var (line, column) = Place(offset);
        return new GesSourceLocation(_source.Name, line, column, ModuleName: "");
    }

    private static string Place(GesSourceLocation location) => $"{location.SourceName}({location.Line},{location.Column})";

    // Makes the shared constants of the other sources visible here; a constant of this source must not shadow one.
    internal void ShareConstants(GesSchemaNames names, Dictionary<string, (GesFileScope Scope, GesSchemaDeclarationSyntax Declaration)> shared)
    {
        foreach (var declaration in _syntax.Declarations)
        {
            if (declaration is not { Kind: GesSchemaDeclarationKind.Constant, Shared: false, Name.Length: > 0 } || names.Shared(declaration.Name) is not { } first || first.Scope == this) continue;
            var location = first.Scope.Location(first.Offset);
            Report(Error(Code.DuplicateName, declaration.Offset, $"Constant '{declaration.Name}' shadows the shared constant at {Place(location)}.", location));
        }

        foreach (var (name, (scope, declaration)) in shared)
            if (scope != this) _constants.TryAdd(name, declaration.Value!);
    }

    // A schema or projection of the set by name, as a type value names it.
    internal GesResolvedDeclaration? SchemaNamed(string name)
        => _all.TryGetValue(name, out var declaration) && declaration.Kind == GesSchemaKind.Schema ? declaration : null;

    // A message or message set of the set by name.
    internal GesResolvedDeclaration? MessageNamed(string name) => _messages.TryGetValue(name, out var declaration) ? declaration : null;

    // The name of the message set that declares exactly these handlers in their order, the first in code-point order
    // when several do; null when none does.
    internal string? MessageSetOf(IReadOnlyList<GesMessageSignature> handlers)
    {
        string? found = null;
        foreach (var declaration in _messages.Values)
        {
            if (declaration.Kind != GesSchemaKind.Messages || declaration.Members.Length != handlers.Count) continue;
            if (found is not null && GesText.CompareScalarOrdinal(declaration.Name, found) >= 0) continue;
            var equal = true;
            for (var index = 0; index < handlers.Count && equal; index++)
            {
                var member = declaration.Members[index];
                equal = handlers[index].Equals(GesMessageSignature.Create(member.Name, Array.ConvertAll(member.Fields, field => field.Unlabeled ? "_" : field.Name)));
            }

            if (equal) found = declaration.Name;
        }

        return found;
    }

    // A handle type of the set by name.
    internal GesResolvedHandle? HandleNamed(string name) => _handles.TryGetValue(name, out var handle) ? handle : null;

    // Only GES's own schemas may name a module of GES.
    internal void CheckModule()
    {
        if (Module == "ges" || Module.StartsWith("ges.", StringComparison.Ordinal)) Report(Error(Code.ReservedName, _syntax.ModuleOffset, $"The module '{Module}' belongs to GES."));
    }

    internal static bool IsReservedName(string name) => name.Length > 3 && name.StartsWith("Ges", StringComparison.Ordinal) && name[3] is >= 'A' and <= 'Z';

    // Only GES's own schemas may declare a name that begins with `Ges` and an uppercase letter, so that no project schema
    // takes the name of a built-in schema or of a runtime type that generated code uses.
    private GesSchemaException? ReservedName(GesSchemaDeclarationSyntax declaration)
    {
        if (declaration.Kind == GesSchemaDeclarationKind.Extension && GesReferenceNames.BelongsToGes(declaration.Name))
            return Error(Code.ReservedName, declaration.Offset, $"The namespace ':{declaration.Name}' belongs to GES.");
        if (declaration.Kind is GesSchemaDeclarationKind.Constant or GesSchemaDeclarationKind.Parameter or GesSchemaDeclarationKind.Extend || !IsReservedName(declaration.Name)) return null;
        return Error(Code.ReservedName, declaration.Offset, $"'{Written(declaration)}' begins with 'Ges' and an uppercase letter, which only GES's own schemas may use.");
    }

    private static string Written(GesSchemaDeclarationSyntax declaration) => NamespaceOf(declaration.Kind) switch
    {
        '@' => "@" + declaration.Name,
        '(' => declaration.Name,
        _ => ":" + declaration.Name
    };

    // Messages, message sets and sets of imports share one namespace; schemas, projections, tag sets, named types, external types and
    // networks the other.
    private static char NamespaceOf(GesSchemaDeclarationKind kind) => kind switch
    {
        GesSchemaDeclarationKind.Constant => '$',
        GesSchemaDeclarationKind.Parameter => ',',
        GesSchemaDeclarationKind.Handle => '@',
        GesSchemaDeclarationKind.Message or GesSchemaDeclarationKind.Messages or GesSchemaDeclarationKind.Imports => '(',
        _ => ':'
    };

    // Judges the name of a declaration, which is one part: reserved, built in or declared before. False when it is declared before, so that
    // the earlier declaration keeps the name.
    private bool DeclareName(GesSchemaDeclarationSyntax declaration, GesSchemaNames names, GesHiddenNames hidden, bool isReserved)
    {
        if (declaration.Name.Length == 0 || declaration.Kind is GesSchemaDeclarationKind.Extend or GesSchemaDeclarationKind.None) return true;
        var error = isReserved ? ReservedName(declaration) : null;
        var kind = NamespaceOf(declaration.Kind);
        if (declaration.Kind != GesSchemaDeclarationKind.Extension)
        {
            if (kind is ':' or '(' && (declaration.Kind == GesSchemaDeclarationKind.External ? IsTaken(declaration.Name) : GesSchemaTypeNames.IsBuiltIn(declaration.Name)))
                error ??= Error(Code.DuplicateName, declaration.Offset, $"'{declaration.Name}' is a built-in type.");
            var first = kind is '$' or ',' ? names.Declare(this, kind, declaration.Name, this, declaration.Offset) : null;
            var isShared = kind == '$' && declaration.Shared;
            if (kind is not ('$' or ',') || isShared) first ??= names.Declare(null, kind, declaration.Name, this, declaration.Offset);
            if (first is { } before)
            {
                var location = before.Scope.Location(before.Offset);
                Report(error ?? Error(Code.DuplicateName, declaration.Offset, declaration.Kind switch
                {
                    GesSchemaDeclarationKind.Constant => $"{(isShared && before.Scope != this ? "Shared constant" : "Constant")} '{declaration.Name}' is declared twice, first at {Place(location)}.",
                    GesSchemaDeclarationKind.Parameter => $"Parameter '{declaration.Name}' is declared twice.",
                    GesSchemaDeclarationKind.Handle => $"Handle type '@{declaration.Name}' is declared twice.",
                    GesSchemaDeclarationKind.Imports => $"Message, message set or set of imports '{declaration.Name}' is declared twice.",
                    GesSchemaDeclarationKind.Message or GesSchemaDeclarationKind.Messages => $"Message or message set '{declaration.Name}' is declared twice.",
                    _ => $"'{declaration.Name}' is declared twice."
                }, location));
                hidden.HideDeclaration(declaration.Name);
                return false;
            }
        }

        if (error is not null) Report(error);
        return true;
    }

    internal void DeclareNames(
        GesSchemaNames names,
        bool isReserved,
        Dictionary<string, GesResolvedDeclaration> all,
        Dictionary<string, GesResolvedDeclaration> messages,
        List<GesResolvedDeclaration> ordered,
        Dictionary<string, GesSchemaDeclarationSyntax> tagSets,
        Dictionary<string, GesResolvedHandle> handles,
        List<GesResolvedHandle> orderedHandles,
        Dictionary<string, (GesFileScope Scope, GesSchemaDeclarationSyntax Declaration)> shared,
        GesNamedUnions unions,
        GesExtensionNames extensions,
        GesExternalNames externals,
        Dictionary<string, GesImportSet> importSets,
        List<GesImportSet> orderedImportSets)
    {
        _externals = externals;
        _tagSets = tagSets;
        _unions = unions;
        _handles = handles;
        _all = all;
        _messages = messages;
        foreach (var declaration in _syntax.Declarations)
        {
            var isFirst = DeclareName(declaration, names, _hidden, isReserved);
            // What is known of a broken declaration is its name. One without a block whose text goes on behind it is broken too.
            if (declaration.IsBroken || declaration.IsIncomplete && declaration.Kind is GesSchemaDeclarationKind.Constant or GesSchemaDeclarationKind.Parameter or GesSchemaDeclarationKind.Handle)
            {
                if (declaration.Name.Length > 0) _hidden.HideDeclaration(declaration.Name);
                continue;
            }

            switch (declaration.Kind)
            {
                case GesSchemaDeclarationKind.TagSet:
                {
                    if (isFirst) tagSets.TryAdd(declaration.Name, declaration);
                    var members = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var tag in declaration.Tags)
                    {
                        if (members.Add(tag)) continue;
                        Report(Error(Code.DuplicateName, declaration.Offset, $"Tag '#{tag}' is listed twice."));
                        declaration.IsBroken = true;
                        break;
                    }

                    break;
                }
                // A named union shares the data namespace with schemas, tag sets and networks.
                case GesSchemaDeclarationKind.Union:
                    if (isFirst) tagSets.TryAdd(declaration.Name, declaration);
                    unions.Declare(declaration, this);
                    break;
                case GesSchemaDeclarationKind.Network:
                    _networks.Add(declaration);
                    break;
                case GesSchemaDeclarationKind.Handle:
                {
                    var handle = new GesResolvedHandle { Name = declaration.Name, Offset = declaration.Offset, Scope = this, Syntax = declaration };
                    if (isFirst) handles.TryAdd(declaration.Name, handle);
                    orderedHandles.Add(handle);
                    _ownHandles.Add(handle);
                    break;
                }
                case GesSchemaDeclarationKind.Extension:
                    DeclareExtension(declaration, extensions);
                    break;
                case GesSchemaDeclarationKind.External:
                {
                    var external = new GesResolvedExternal { Syntax = declaration, Scope = this };
                    if (isFirst) externals.ByName.TryAdd(declaration.Name, external);
                    externals.Ordered.Add(external);
                    _ownExternals.Add(external);
                    break;
                }
                case GesSchemaDeclarationKind.Imports:
                {
                    var set = new GesImportSet(this, declaration);
                    if (isFirst) importSets.TryAdd(declaration.Name, set);
                    orderedImportSets.Add(set);
                    break;
                }
                case GesSchemaDeclarationKind.Extend:
                    // Declares no name; its fields join their schema once all of them are known.
                    break;
                case GesSchemaDeclarationKind.Constant:
                    _constants.TryAdd(declaration.Name, declaration.Value!);
                    if (declaration.Shared) shared.TryAdd(declaration.Name, (this, declaration));
                    break;
                case GesSchemaDeclarationKind.Parameter:
                    Parameters.TryAdd(declaration.Name, declaration.Type!);
                    break;
                default:
                    var resolved = new GesResolvedDeclaration
                    {
                        Kind = declaration.Kind switch
                        {
                            GesSchemaDeclarationKind.Schema or GesSchemaDeclarationKind.Projection => GesSchemaKind.Schema,
                            GesSchemaDeclarationKind.Message => GesSchemaKind.Message,
                            _ => GesSchemaKind.Messages
                        },
                        Name = declaration.Name,
                        Offset = declaration.Offset,
                        Scope = this,
                        Syntax = declaration,
                        Tags = declaration.Tags
                    };
                    AddPossible(declaration, resolved);
                    if (isFirst && _hidden.MayDeclare(declaration.Name)) resolved.AddAnyPossible();
                    if (isFirst) (resolved.Kind == GesSchemaKind.Schema ? all : messages).TryAdd(declaration.Name, resolved);
                    ordered.Add(resolved);
                    _own.Add(resolved);
                    break;
            }
        }
    }

    // A handle type's state, when it has one, is a declared, non-abstract schema; the root of a type attached to or keyed by one
    // is a handle type without a root itself; its id, part and revision are resolved like field types, without lets.
    internal void ResolveHandles(Dictionary<string, GesResolvedDeclaration> all)
    {
        _lets.Clear();
        foreach (var handle in _ownHandles)
        {
            var syntax = handle.Syntax;
            try { handle.State = ResolveState(handle, all); }
            catch (GesSchemaException error)
            {
                handle.IsStateBroken = true;
                Report(error);
            }

            try
            {
                if (syntax.Version == GesHandleVersionKind.GesHash && syntax.State.Length == 0)
                    throw Error(Code.InvalidHandle, syntax.VersionOffset, $"'@{handle.Name}' has no state, whose content hash 'hash(#ges)' would be its version.");
                if (syntax.Revision is { } revision) handle.Revision = ResolveRevision(revision, all);
            }
            catch (GesSchemaException error) { Report(error); }

            try
            {
                if (syntax.Root.Length > 0) handle.Root = ResolveRoot(handle);
            }
            catch (GesSchemaException error)
            {
                handle.IsRootBroken = true;
                Report(error);
            }

            if (handle.IsLease)
            {
                try { ResolveLeaseTimes(handle); }
                catch (GesSchemaException error) { Report(error); }
            }

            if (syntax.OnRemoveOffset > 0)
            {
                if (!handle.IsKeyed)
                    Report(Error(Code.InvalidHandle, syntax.OnRemoveOffset, $"Only a type keyed by a root has 'on remove'; '@{handle.Name}' {(handle.Attached ? "is attached to its root and always removed with it" : "has no root")}."));
                else if (syntax.OnRemove != GesRemovePolicy.Keep && (syntax.State.Length == 0 || handle.Root is { Syntax.State.Length: 0 }))
                    Report(Error(Code.InvalidHandle, syntax.OnRemoveOffset, $"'@{(syntax.State.Length == 0 ? handle.Name : handle.Root!.Name)}' has no state, so its entries are not stored and 'on remove' can only keep."));
            }

            if (syntax.Id is null) continue;
            try
            {
                var id = ResolveHandleKey(syntax.Id, all, syntax.Root.Length > 0 ? "part" : "id");
                if (id.Kind == GesSchemaTypeKind.Number)
                    foreach (var bound in new[] { id.Constraints.Lower!, id.Constraints.Upper! })
                        if (bound.IsParameter) throw Error(Code.InvalidHandle, bound.Offset, "A handle type's bounds are literals or constants, never parameters.");
                        else if (bound.Value.Exponent + Digits(bound.Value.Significand) > 18)
                            throw Error(Code.InvalidHandle, bound.Offset, "An integer id or part lies within 18 digits.");
                handle.Id = id;
            }
            catch (GesSchemaException error)
            {
                handle.IsIdBroken = true;
                Report(error);
            }
        }
    }

    private GesResolvedDeclaration? ResolveState(GesResolvedHandle handle, Dictionary<string, GesResolvedDeclaration> all)
    {
        var syntax = handle.Syntax;
        if (syntax.State.Length == 0) return null;
        RefuseExternal(syntax.State, syntax.StateOffset);
        if (!all.TryGetValue(syntax.State, out var state) || state.Kind != GesSchemaKind.Schema)
            throw Missing(GesMissing.Type, syntax.State, Code.InvalidHandle, syntax.StateOffset, $"The state of '@{handle.Name}', ':{syntax.State}', is no declared schema.");
        if (state.Abstract) throw Error(Code.InvalidHandle, syntax.StateOffset, $"The state of '@{handle.Name}', ':{syntax.State}', is abstract.");
        return state;
    }

    // The root of a type, which has none itself. A lease type and the type it leases both have a state, and a type has at most one lease type.
    private GesResolvedHandle ResolveRoot(GesResolvedHandle handle)
    {
        var syntax = handle.Syntax;
        var root = Handle(syntax.Root, syntax.RootOffset);
        if (root.Syntax.Root.Length > 0) throw Error(Code.InvalidHandle, syntax.RootOffset, $"'@{syntax.Root}' has a root itself; a root has none.");
        if (!handle.IsLease) return root;
        if (syntax.State.Length == 0) throw Error(Code.InvalidHandle, syntax.RootOffset, $"'@{handle.Name}' has no state; that of a lease type is the record its owner gives the holder.");
        if (root.Syntax.State.Length == 0) throw Error(Code.InvalidHandle, syntax.RootOffset, $"'@{root.Name}' has no state, so it has no entries to lease.");
        if (root.Leased) throw Error(Code.InvalidHandle, syntax.RootOffset, $"'@{root.Name}' has two lease types; a type has at most one.");
        root.Leased = true;
        return root;
    }

    // The shortest and longest `idle` time and the longest `grace` time of a lease type, in microseconds: 10s, 24h and 1h.
    private const long MinimumIdleMicroseconds = 10_000_000;
    private const long MaximumIdleMicroseconds = 86_400_000_000;
    private const long MaximumGraceMicroseconds = 3_600_000_000;

    private void ResolveLeaseTimes(GesResolvedHandle handle)
    {
        var syntax = handle.Syntax;
        var idle = Microseconds(syntax.Idle!, "The idle time of a lease", Code.InvalidHandle, MaximumIdleMicroseconds);
        if (idle.Down < MinimumIdleMicroseconds || idle.Up > MaximumIdleMicroseconds)
            throw Error(Code.InvalidHandle, syntax.Idle!.Offset, "The idle time of a lease lies between 10s and 86400s.");
        handle.IdleMicroseconds = idle.Up;
        if (syntax.Grace is not { } written) return;
        var grace = Microseconds(written, "The grace time of a lease", Code.InvalidHandle, MaximumGraceMicroseconds);
        if (grace.Down < 0 || grace.Up > MaximumGraceMicroseconds)
            throw Error(Code.InvalidHandle, written.Offset, "The grace time of a lease lies between 0s and 3600s.");
        handle.GraceMicroseconds = grace.Up;
    }

    // An id or part as written, or a named type whose single alternative is one, through other named types too; it resolves to
    // that alternative, so the canonical form, hash and wire are those of the type written in place. An id may be a List or a
    // schema as well, whose form waits for the fields of every schema.
    private GesResolvedType ResolveHandleKey(GesSchemaTypeSyntax syntax, Dictionary<string, GesResolvedDeclaration> all, string role)
    {
        if (syntax.Kind != GesSchemaTypeKind.Reference) return ResolveType(syntax, all);
        RefuseExternal(syntax.Name, syntax.Offset);
        var named = IsNamedType(syntax.Name);
        if (named ? _unions.Resolve(syntax.Name, all) is not [var only] || !(IsHandleKey(only) || (role == "id" && HoldsValues(only)))
            : role != "id" || !all.TryGetValue(syntax.Name, out var schema) || schema.Kind != GesSchemaKind.Schema)
            throw (named || all.ContainsKey(syntax.Name) ? Mismatch(syntax.Name, Code.InvalidHandle, syntax.Offset, GesSchemaSourceReader.HandleKeyRule(role))
                : Missing(GesMissing.Type, syntax.Name, Code.InvalidHandle, syntax.Offset, GesSchemaSourceReader.HandleKeyRule(role)));
        return named ? ResolveType(syntax, all)
            : new GesResolvedType { Kind = GesSchemaTypeKind.Reference, Reference = all[syntax.Name], ReferenceName = syntax.Name, Offset = syntax.Offset };
    }

    private static bool HoldsValues(GesResolvedType type) => type.Kind is GesSchemaTypeKind.List or GesSchemaTypeKind.Reference;

    // Replaces an id of several values by the Text it is, of the longest canonical text, with its form.
    internal void ResolveIdForm(GesResolvedHandle handle)
    {
        try { handle.Id = IdForm(handle); }
        catch (GesSchemaException error)
        {
            handle.IsIdBroken = true;
            Report(error);
        }
    }

    private GesResolvedType IdForm(GesResolvedHandle handle)
    {
        var type = handle.Id;
        if (!HoldsValues(type)) return type;
        if (type.Reference?.IsIncomplete == true) throw GesSchemaException.Hidden();
        if (type.Reference?.Syntax.Open == true) throw Error(Code.InvalidExtend, type.Offset, $"The id of '@{handle.Name}' cannot be ':{type.Reference.Name}', which is open; an added field would change the text of every id.");
        if (GesIdForm.Refusal(type) is { } reason) throw Error(Code.InvalidHandle, type.Offset, $"The id of '@{handle.Name}' cannot be this type: {reason}.");
        var form = new GesIdForm(type.Reference?.Name ?? "", GesSchemaBinder.BindId(this, type), GesSchemaCanonical.IdForm(type));
        if (form.MaxLength > GesIdForm.LargestLength)
            throw Error(Code.InvalidHandle, type.Offset, $"The longest text of an id of '@{handle.Name}' has {form.MaxLength} bytes, more than {GesIdForm.LargestLength}.");
        return new GesResolvedType { Kind = GesSchemaTypeKind.Text, Max = form.MaxLength, IdForm = form, Named = type.Named, Offset = type.Offset };
    }

    private static bool IsHandleKey(GesResolvedType type) => type.Kind switch
    {
        GesSchemaTypeKind.Number => type.Constraints is { Integer: true, Wrapping: false, Lower: not null, Upper: not null, Step: null, Delta: null },
        GesSchemaTypeKind.Text => type.Max is not null,
        _ => false
    };

    // `revision` is an integer Number without a range, `revision max n` one between 0 and n, whose maximum lies within 18 digits.
    private GesResolvedType ResolveRevision(GesSchemaTypeSyntax revision, Dictionary<string, GesResolvedDeclaration> all)
    {
        var type = ResolveType(revision, all);
        if (type.Constraints.Upper is { } upper)
        {
            if (upper.IsParameter) throw Error(Code.InvalidHandle, upper.Offset, "A revision's maximum is a literal or a constant, never a parameter.");
            if (upper.Value.Significand <= 0 || upper.Value.Exponent < 0 || upper.Value.Exponent + Digits(upper.Value.Significand) > 18)
                throw Error(Code.InvalidHandle, upper.Offset, "A revision's maximum is a positive integer within 18 digits.");
        }

        return type;
    }


    private GesResolvedHandle Handle(string name, int offset)
        => _handles.TryGetValue(name, out var handle) ? handle : throw Missing(GesMissing.HandleType, name, Code.UnknownName, offset, $"Handle type '@{name}' is not declared.");

    internal void Resolve(Dictionary<string, GesResolvedDeclaration> all, Dictionary<string, GesResolvedDeclaration> messages)
    {
        foreach (var declaration in _own)
        {
            var syntax = declaration.Syntax;
            if (declaration.Kind == GesSchemaKind.Messages)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var members = new List<GesResolvedDeclaration>(syntax.Members.Length);
                for (var index = 0; index < syntax.Members.Length; index++)
                {
                    var name = syntax.Members[index];
                    try
                    {
                        if (!seen.Add(name)) throw Error(Code.DuplicateName, syntax.MemberOffsets[index], $"Message '{name}' is listed twice.");
                        if (!messages.TryGetValue(name, out var member) || member.Kind != GesSchemaKind.Message)
                            throw Missing(GesMissing.Message, name, Code.UnknownName, syntax.MemberOffsets[index], member is null ? $"Message '{name}' is not declared." : $"'{name}' is a message set; a set lists messages.");
                        members.Add(member);
                    }
                    catch (GesSchemaException error)
                    {
                        declaration.AddPossible(name);
                        Report(error);
                    }
                }

                declaration.Members = members.ToArray();
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            // A set's parameter cannot be named `message`, which the set's value names the carried message by.
            if (declaration.Kind == GesSchemaKind.Messages) names.Add(GesSchemaSet.MessageLabel);
            var tags = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in syntax.Tags)
            {
                if (tags.Add(tag)) continue;
                Report(Error(Code.DuplicateName, syntax.Offset, $"Tag '#{tag}' is listed twice."));
                break;
            }

            _holder = declaration;
            declaration.Lets = ResolveLets(declaration, names);
            var fields = new List<GesResolvedField>(syntax.Fields.Length);
            var recursive = false;
            for (var index = 0; index < syntax.Fields.Length; index++)
            {
                var field = syntax.Fields[index];
                // The first field of a name counts; a later one is judged by its own rules all the same.
                var isFirst = names.Add(field.Name);
                if (!isFirst)
                    Report(Error(Code.DuplicateName, field.Offset, declaration.Kind == GesSchemaKind.Messages && field.Name == GesSchemaSet.MessageLabel
                        ? $"A parameter of '{declaration.Name}' cannot be named '{GesSchemaSet.MessageLabel}', which names the carried message."
                        : $"'{field.Name}' is declared twice in '{declaration.Name}'."));
                try
                {
                    var resolved = ResolveField(field, index, declaration.Kind, all);
                    CheckDepth(field.Alternatives, resolved.Alternatives, declaration, top: true);
                    if (resolved.Alternatives[0].Depth > 0)
                    {
                        if (syntax.Open) throw Error(Code.InvalidExtend, field.Alternatives[0].DepthOffset, "A schema with a List with depth is not open.");
                        if (recursive) throw Error(Code.InvalidConstraint, field.Alternatives[0].DepthOffset, "A schema holds at most one List with depth.");
                        recursive = true;
                    }

                    if (isFirst) fields.Add(resolved);
                    else declaration.AddPossible(field.Name);
                }
                catch (GesSchemaException error)
                {
                    declaration.AddPossible(field.Name);
                    Report(error);
                }
            }

            _holder = null;
            declaration.Fields = fields.ToArray();
            if (declaration.Kind != GesSchemaKind.Schema) ResolveArgumentDefaults(declaration);
        }
    }

    // The own field of a declaration as it was written, or null for a broken one and a repeated name.
    private static GesResolvedField? Own(GesResolvedDeclaration declaration, GesSchemaFieldSyntax written)
        => Array.Find(declaration.Fields, field => IsOwn(declaration, field, written));

    private static bool IsOwn(GesResolvedDeclaration declaration, GesResolvedField field, GesSchemaFieldSyntax written)
        => field.Offset == written.Offset && field.Scope == declaration.Scope && field.Name == written.Name;

    // Resolves the fields of the `extend schema` blocks in their own file, whose constants they use, and finds the schemas they extend.
    internal void ResolveExtends(Dictionary<string, GesResolvedDeclaration> all, List<GesFieldAddition> additions)
    {
        _lets.Clear();
        foreach (var syntax in _syntax.Declarations)
        {
            if (syntax.Kind != GesSchemaDeclarationKind.Extend) continue;
            if (syntax.IsBroken)
            {
                // Without a legible name it may extend any open schema.
                foreach (var schema in all.Values)
                    if (schema.Name == syntax.Name || syntax.Name.Length == 0 && schema.Syntax.Open) schema.AddAnyPossible();
                continue;
            }

            GesResolvedDeclaration? target = null;
            try { target = ExtendedSchema(syntax, all); }
            catch (GesSchemaException error) { Report(error); }

            // What the block may add to the schema, also where the schema takes none.
            var named = all.TryGetValue(syntax.Name, out var found) ? found : null;
            if (named is not null) AddPossible(syntax, named);
            var location = Location(syntax.Offset);
            var fields = new List<GesResolvedField>(syntax.Fields.Length);
            for (var index = 0; index < syntax.Fields.Length; index++)
            {
                var written = syntax.Fields[index];
                try
                {
                    var field = ResolveField(written, index, GesSchemaKind.Schema, all);
                    if (named is not null) CheckDepth(written.Alternatives, field.Alternatives, named, top: true);
                    if (field.Alternatives[0].Depth > 0) throw Error(Code.InvalidExtend, written.Alternatives[0].DepthOffset, "An added field makes no schema recursive.");
                    if (target is null) named?.AddPossible(field.Name);
                    else
                        fields.Add(new GesResolvedField
                        {
                            Name = field.Name,
                            Alternatives = field.Alternatives,
                            Marker = field.Marker,
                            Offset = field.Offset,
                            Scope = this,
                            AddedBy = location,
                            AddedAt = syntax.Offset,
                            AddedTo = target.Name
                        });
                }
                catch (GesSchemaException error)
                {
                    named?.AddPossible(written.Name);
                    Report(error);
                }
            }

            if (target is not null) additions.Add(new GesFieldAddition { Target = target, Fields = fields.ToArray(), Scope = this });
        }
    }

    private GesResolvedDeclaration ExtendedSchema(GesSchemaDeclarationSyntax syntax, Dictionary<string, GesResolvedDeclaration> all)
    {
        RefuseExternal(syntax.Name, syntax.TargetOffset);
        if (!all.TryGetValue(syntax.Name, out var target)) throw Missing(GesMissing.Type, syntax.Name, Code.UnknownName, syntax.TargetOffset, $"Schema '{syntax.Name}' is not declared.");
        if (target.Syntax.Open) return target;
        var declared = target.Scope.Location(target.Offset);
        throw Mismatch(syntax.Name, Code.InvalidExtend, syntax.TargetOffset, target.IsProjection ? $"':{syntax.Name}' is a projection, which is never extended; extend its source."
            : $"':{syntax.Name}' is not open; only an 'open schema' takes added fields, and it is declared at {Place(declared)}.", declared);
    }

    // Adds the fields of a block to its complete schema: each name is new there, and the later of two blocks is wrong.
    internal void AddFields(GesFieldAddition addition)
    {
        var target = addition.Target;
        var fields = addition.Fields;
        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];
            var first = Array.Find(target.Fields, other => other.Name == field.Name) ?? (Array.FindIndex(fields, 0, index, other => other.Name == field.Name) is var earlier and >= 0 ? fields[earlier] : null);
            var other = first is not null ? first.Scope.Location(first.Offset)
                : Array.Find(target.Computed, computed => computed.Name == field.Name) is { } derived ? derived.Scope.Location(derived.Offset)
                : Array.Find(target.Lets, let => let.Name == field.Name) is { } constant ? target.Scope.Location(constant.Offset) : null;
            if (other is null) continue;
            Report(Error(Code.DuplicateName, field.Offset, $"':{target.Name}' already has '{field.Name}', {(first?.AddedBy is null ? "declared" : "added")} at {Place(other)}.", other));
            fields = Array.FindAll(fields, kept => kept != field);
            index--;
        }

        target.Add(fields);
    }

    // An argument default is a literal number or constant, a Boolean, a tag of the argument's single type or the empty List
    // or Map; it fills a missing argument in a lenient read, so a defaulted argument is required on the wire. A set's
    // parameters follow the same rules.
    private void ResolveArgumentDefaults(GesResolvedDeclaration declaration)
    {
        foreach (var argument in declaration.Syntax.Fields)
        {
            if (argument.Default is not { } written || Own(declaration, argument) is not { } field) continue;
            try
            {
                // `[:]` is the empty Map here, never a record literal.
                var emptyMap = written.Record is { Length: 0 } && field.Alternatives[0].Kind == GesSchemaTypeKind.Map;
                if (written.Value is { Name.Length: > 0 } || (written.Record is not null && !emptyMap))
                    throw Error(Code.InvalidDefault, written.Offset, "An argument default is a literal or a constant.");
                if (field.Marker == GesSchemaFieldMarker.Optional) throw Error(Code.InvalidDefault, written.Offset, "An argument is optional or has a default, not both.");
                if (field.Alternatives.Length != 1) throw Error(Code.InvalidDefault, written.Offset, "A union argument takes no default.");
                field.Default = ResolveDefault(field.Alternatives[0], written);
            }
            catch (GesSchemaException error) { Report(error); }
        }
    }

    // The schema a `with` takes its fields from, or null for a broken `with`.
    internal GesResolvedDeclaration? TakenSchema(GesSchemaWithSyntax with)
    {
        try
        {
            RefuseExternal(with.Name, with.Offset);
            if (!_all.TryGetValue(with.Name, out var source) || source.Kind != GesSchemaKind.Schema)
                throw Missing(GesMissing.Type, with.Name, Code.UnknownName, with.Offset, $"Schema '{with.Name}' is not declared.");
            return source;
        }
        catch (GesSchemaException error)
        {
            Report(error);
            return null;
        }
    }

    // The source of a projection, or null for a broken one.
    internal GesResolvedDeclaration? ProjectionSource(GesResolvedDeclaration projection)
    {
        var syntax = projection.Syntax;
        try
        {
            RefuseExternal(syntax.State, syntax.StateOffset);
            if (!_all.TryGetValue(syntax.State, out var source) || source.Kind != GesSchemaKind.Schema)
                throw Missing(GesMissing.Type, syntax.State, Code.InvalidProjection, syntax.StateOffset, $"The source of '{projection.Name}', ':{syntax.State}', is no declared schema or projection.");
            if (source.Abstract) throw Error(Code.InvalidProjection, syntax.StateOffset, $"The source of '{projection.Name}', ':{syntax.State}', is abstract.");
            if (source.Packed) throw Error(Code.InvalidProjection, syntax.StateOffset, $"The source of '{projection.Name}', ':{syntax.State}', is packed.");
            return source;
        }
        catch (GesSchemaException error)
        {
            Report(error);
            return null;
        }
    }

    // Copies the fields that `with` takes in place, after every schema it takes is composed, then resolves the defaults,
    // which may name a taken field. The taken fields keep their file and their defaults, unless `all optional` drops them. `sources` holds
    // the schema of each `with`, null for a broken one, whose fields nobody knows.
    internal void Compose(GesResolvedDeclaration declaration, GesResolvedDeclaration?[] sources)
    {
        var syntax = declaration.Syntax;
        var merged = new List<GesResolvedField>();
        var origins = new List<int>();
        var takes = new List<(GesResolvedDeclaration, GesSchemaWithSyntax)>();
        for (var at = 0; at < sources.Length; at++)
        {
            var with = syntax.Withs[at];
            if (sources[at] is { } source && IsLeftOutKnown(source, with)) declaration.AddPossible(source, with.Without);
            else
            {
                sources[at] = null;
                declaration.AddAnyPossible();
            }
        }

        var next = 0;
        for (var index = 0; index <= syntax.Fields.Length; index++)
        {
            for (var at = 0; at < sources.Length; at++)
            {
                var with = syntax.Withs[at];
                if (with.Position != index || sources[at] is not { } source) continue;
                takes.Add((source, with));
                foreach (var field in source.Fields)
                {
                    if (Array.IndexOf(with.Without, field.Name) >= 0) continue;
                    var marker = field.Marker;
                    if (with.AllOptional)
                        marker = field.Alternatives.Length > 1 && Array.Exists(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing) ? GesSchemaFieldMarker.None : GesSchemaFieldMarker.Optional;
                    merged.Add(new GesResolvedField
                    {
                        Name = field.Name,
                        Unlabeled = field.Unlabeled,
                        Alternatives = field.Alternatives,
                        Marker = marker,
                        Block = field.Block,
                        BlockOffset = field.BlockOffset,
                        Default = with.AllOptional ? null : field.Default,
                        IsDefaultBroken = !with.AllOptional && field.IsDefaultBroken,
                        Offset = field.Offset,
                        Scope = field.Scope
                    });
                    origins.Add(with.Offset);
                }
            }

            if (index == syntax.Fields.Length) break;
            // The fields that were resolved still stand in written order.
            if (next == declaration.Fields.Length || !IsOwn(declaration, declaration.Fields[next], syntax.Fields[index])) continue;
            var own = declaration.Fields[next++];
            merged.Add(own);
            origins.Add(-1);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var let in declaration.Lets) names.Add(let.Name);
        // A `with` whose fields do not fit gives one error.
        HashSet<int>? wrong = null;
        for (var index = 0; index < merged.Count; index++)
        {
            var field = merged[index];
            var isOwn = origins[index] < 0;
            var offset = isOwn ? field.Offset : origins[index];
            if (!names.Add(field.Name))
            {
                if (isOwn || (wrong ??= []).Add(offset)) Report(Error(Code.DuplicateName, offset, $"'{field.Name}' is declared twice in '{declaration.Name}'."));
                declaration.AddPossible(field.Name);
                merged.RemoveAt(index);
                origins.RemoveAt(index--);
            }
            else if (field.Marker == GesSchemaFieldMarker.Key && index != 0 && (isOwn || (wrong ??= []).Add(offset)))
                Report(Error(Code.InvalidKey, offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union."));
        }

        for (var index = 0; index < merged.Count; index++)
        {
            if (origins[index] < 0 || merged[index].Default is not { Kind: GesSchemaDefaultKind.Field } fallback || merged.Exists(field => field.Name == fallback.Name)) continue;
            if (!declaration.MayHave(fallback.Name) && (wrong ??= []).Add(origins[index]))
                Report(Error(Code.InvalidDefault, origins[index], $"'{merged[index].Name}' defaults to '{fallback.Name}', which 'without' leaves out."));
            merged[index].Default = null;
            merged[index].IsDefaultBroken = true;
        }

        try { ComposeBlock(declaration, merged, origins); }
        catch (GesSchemaException error) { Report(error); }
        declaration.Fields = merged.ToArray();
        declaration.Takes = takes.ToArray();
        declaration.Computed = DeclareComputed(declaration, ComputedEntries(declaration, sources), names);
        _lets.Clear();
        foreach (var let in declaration.Lets) _lets[let.Name] = let;
        _holder = declaration;
        ResolveDefaults(declaration);
        _holder = null;
    }

    // Whether a composed schema has every field that a `with` leaves out.
    private bool IsLeftOutKnown(GesResolvedDeclaration source, GesSchemaWithSyntax with)
    {
        for (var index = 0; index < with.Without.Length; index++)
        {
            var name = with.Without[index];
            if (Array.Exists(source.Fields, field => field.Name == name) || Array.Exists(source.Computed, field => field.Name == name)) continue;
            if (source.MayHave(name)) continue;
            Report(Error(Code.UnknownName, with.WithoutOffsets[index], $"'{name}' is no field of '{source.Name}'."));
            return false;
        }

        return true;
    }

    // Copies the fields a projection takes from its composed source along their paths (specs/Schemas.md#projections). A
    // field keeps its type, file and marker; a path through an optional Record makes it optional without default, a key
    // stays one only when taken bare, and a sibling default only when the sibling is taken bare too.
    internal void ComposeProjection(GesResolvedDeclaration declaration)
    {
        var syntax = declaration.Syntax;
        if (declaration.Source is not { } source)
        {
            // Nobody knows what it takes, beside the names it writes.
            declaration.AddPossible(null);
            if (syntax.TakesAll) declaration.AddAnyPossible();
            foreach (var entry in syntax.Taken) declaration.AddPossible(entry.Name);
            return;
        }

        if (syntax.TakesAll) declaration.AddPossible(source, []);
        var taken = syntax.TakesAll
            ? Array.ConvertAll(source.Fields, field => new GesSchemaTakenSyntax { Name = field.Name, Path = [field.Name], PathOffsets = [syntax.StateOffset], Offset = syntax.StateOffset })
            : syntax.Taken;
        var fields = new List<GesResolvedField>(taken.Length);
        var paths = new List<GesResolvedField[]>(taken.Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < taken.Length; index++)
        {
            var entry = taken[index];
            try
            {
                if (!names.Add(entry.Name)) throw Error(Code.InvalidProjection, entry.Offset, $"'{entry.Name}' is taken twice by '{declaration.Name}'.");
                var field = Taken(source, entry, index, out var path);
                if (field.Default is { Kind: GesSchemaDefaultKind.Field } fallback
                    && (path.Length != 1 || !Array.Exists(taken, other => other.Name == fallback.Name && other.Path is [var only] && only == fallback.Name)))
                    throw MissingField(declaration, fallback.Name, Code.InvalidDefault, entry.Offset, $"'{field.Name}' defaults to '{fallback.Name}', which '{declaration.Name}' does not take under its name.");
                fields.Add(field);
                paths.Add(path);
            }
            catch (GesSchemaException error)
            {
                declaration.AddPossible(entry.Name);
                Report(error);
            }
        }

        declaration.Fields = fields.ToArray();
        declaration.Paths = paths.ToArray();
    }

    // The field at the end of one taken path, as the projection holds it.
    private GesResolvedField Taken(GesResolvedDeclaration source, GesSchemaTakenSyntax entry, int index, out GesResolvedField[] path)
    {
        var holder = source;
        path = new GesResolvedField[entry.Path.Length];
        var throughOptional = false;
        for (var segment = 0; segment < path.Length; segment++)
        {
            var name = entry.Path[segment];
            var field = Array.Find(holder.Fields, candidate => candidate.Name == name);
            if (field is null)
                throw MissingField(holder, name, Code.InvalidProjection, entry.PathOffsets[segment], Array.Exists(holder.Computed, computed => computed.Name == name)
                    ? $"'{name}' of '{holder.Name}' is computed; a projection takes stored fields."
                    : $"'{name}' is no field of '{holder.Name}'.");
            path[segment] = field;
            if (segment == path.Length - 1) break;
            if (field.Alternatives is not [{ Kind: GesSchemaTypeKind.Reference, Reference: { } record }])
                throw Error(Code.InvalidProjection, entry.PathOffsets[segment + 1], $"'{name}' of '{holder.Name}' is no Record, so a path cannot continue through it.");
            throughOptional |= field.Marker == GesSchemaFieldMarker.Optional;
            holder = record;
        }

        var last = path[path.Length - 1];
        if (Array.Exists(last.Alternatives, alternative => alternative.Depth > 0))
            throw Error(Code.InvalidProjection, entry.PathOffsets[path.Length - 1], $"'{last.Name}' is a recursive List, which a projection does not take.");
        var bare = path.Length == 1 && entry.Path[0] == entry.Name;
        var marker = last.Marker;
        if (marker == GesSchemaFieldMarker.Key)
        {
            if (!bare) marker = GesSchemaFieldMarker.None;
            else if (index != 0) throw Error(Code.InvalidKey, entry.Offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union.");
        }

        if (throughOptional)
            marker = last.Alternatives.Length > 1 && Array.Exists(last.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing) ? GesSchemaFieldMarker.None : GesSchemaFieldMarker.Optional;
        return new GesResolvedField
        {
            Name = entry.Name,
            Unlabeled = last.Unlabeled,
            Alternatives = last.Alternatives,
            Marker = marker,
            Default = throughOptional ? null : last.Default,
            IsDefaultBroken = !throughOptional && last.IsDefaultBroken,
            Offset = last.Offset,
            Scope = last.Scope
        };
    }

    // The computed fields in written order: own ones, and those of a schema taken by `with` where the `with` stands, without
    // the names it leaves out; `all optional` makes taken numbers optional.
    private List<GesResolvedComputed> ComputedEntries(GesResolvedDeclaration declaration, GesResolvedDeclaration?[] sources)
    {
        var entries = new List<GesResolvedComputed>();
        var syntax = declaration.Syntax;
        var withIndex = 0;
        var ownIndex = 0;
        while (withIndex < syntax.Withs.Length || ownIndex < syntax.Computed.Length)
        {
            if (ownIndex == syntax.Computed.Length || withIndex < syntax.Withs.Length && syntax.Withs[withIndex].Sequence < syntax.Computed[ownIndex].Sequence)
            {
                var with = syntax.Withs[withIndex];
                foreach (var taken in sources[withIndex++]?.Computed ?? [])
                {
                    if (Array.IndexOf(with.Without, taken.Name) >= 0) continue;
                    entries.Add(new GesResolvedComputed
                    {
                        Name = taken.Name,
                        Kind = taken.Kind,
                        Unit = taken.Unit,
                        Integer = taken.Integer,
                        Optional = taken.Optional || with.AllOptional && taken.Kind != GesSchemaTypeKind.Boolean,
                        Offset = taken.Offset,
                        Scope = taken.Scope,
                        Syntax = taken.Syntax,
                        Lets = taken.Lets
                    });
                }

                continue;
            }

            var field = syntax.Computed[ownIndex++];
            entries.Add(new GesResolvedComputed
            {
                Name = field.Name,
                Kind = field.Alternatives[0].Kind,
                Unit = field.Alternatives[0].Unit,
                Integer = field.Alternatives[0].Constraints.Integer,
                Optional = field.Marker == GesSchemaFieldMarker.Optional,
                Offset = field.Offset,
                Scope = this,
                Syntax = field,
                Lets = declaration.Lets
            });
        }

        return entries;
    }

    // A default is a number, a Boolean, a tag or a text of the field's single type, a record literal of a schema, `[:]` of a Map, `[]`
    // of a List, or a sibling field of the same type whose value it
    // takes; chains resolve in dependency order and must not form a cycle.
    private void ResolveDefaults(GesResolvedDeclaration declaration)
    {
        foreach (var written in declaration.Syntax.Fields)
        {
            if (written.Default is not { } value || Own(declaration, written) is not { } field) continue;
            try { field.Default = ResolveDefault(declaration, field, value); }
            catch (GesSchemaException error)
            {
                field.IsDefaultBroken = true;
                Report(error);
            }
        }

        foreach (var field in declaration.Fields)
        {
            HashSet<GesResolvedField>? seen = null;
            for (var current = field; current.Default is { Kind: GesSchemaDefaultKind.Field } fallback;)
            {
                if (!(seen ??= []).Add(current))
                {
                    // One error for the cycle at its first field. Without defaults no later field meets it again.
                    if (current == field) Report(Error(Code.Cycle, field.Default!.Offset, $"The defaults of '{field.Name}' form a cycle."));
                    else break;
                    foreach (var member in seen)
                    {
                        member.Default = null;
                        member.IsDefaultBroken = true;
                    }

                    break;
                }

                current = Array.Find(declaration.Fields, candidate => candidate.Name == fallback.Name)!;
            }
        }
    }

    private GesResolvedDefault ResolveDefault(GesResolvedDeclaration declaration, GesResolvedField field, GesSchemaDefaultSyntax written)
    {
        if (field.Marker == GesSchemaFieldMarker.Key) throw Error(Code.InvalidDefault, written.Offset, "A key takes no default.");
        if (Array.Exists(field.Alternatives, alternative => alternative.Anchor != GesSchemaAnchorKind.None))
            throw Error(Code.InvalidDefault, written.Offset, "A dependent field takes no default; its anchor decides its values.");
        var name = written.Value?.Name ?? "";
        if (name.Length > 0 && Array.Exists(declaration.Computed, candidate => candidate.Name == name))
            throw Error(Code.InvalidDefault, written.Offset, $"'{name}' is computed; a default names a stored field.");
        var sibling = name.Length > 0 ? Array.Find(declaration.Fields, candidate => candidate.Name == name) : null;
        if (sibling is not null)
        {
            var type = GesSchemaCanonical.DefaultType(field.Alternatives);
            if (type is null) throw Error(Code.InvalidDefault, written.Offset, $"The type of '{field.Name}' belongs to it alone, as a union, Flags or a closed Tag written in place does; a tag set can be shared.");
            if (type != GesSchemaCanonical.DefaultType(sibling.Alternatives)) throw Error(Code.InvalidDefault, written.Offset, $"'{name}' has another type than '{field.Name}'.");
            if ((sibling.Marker == GesSchemaFieldMarker.Optional) != (field.Marker == GesSchemaFieldMarker.Optional))
                throw Error(Code.InvalidDefault, written.Offset, "A field and the field it defaults to are both optional or both not.");
            return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Field, Name = name, Offset = written.Offset };
        }

        if (name.Length > 0 && !_lets.ContainsKey(name)) throw MissingField(declaration, name, Code.UnknownName, written.Value!.Offset, $"'{name}' is neither a field nor a let of '{declaration.Name}'.");
        if (field.Marker == GesSchemaFieldMarker.Optional) throw Error(Code.InvalidDefault, written.Offset, "An optional field takes its default only from another optional field.");
        if (field.Alternatives.Length != 1) throw Error(Code.InvalidDefault, written.Offset, "A union takes its default only from another field.");
        return ResolveDefault(field.Alternatives[0], written);
    }

    private GesResolvedDefault ResolveDefault(GesResolvedType type, GesSchemaDefaultSyntax written)
    {
        switch (type.Kind)
        {
            // A fixed List fills its missing elements with the default of its single element type.
            case GesSchemaTypeKind.List when type.Exact:
                if (type.Element is not [{ } element])
                    throw Error(Code.InvalidDefault, written.Offset, "A fixed List takes its default for its single element type.");
                return ResolveDefault(element, written);
            case GesSchemaTypeKind.Boolean when written.Boolean is { } boolean:
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Boolean, Boolean = boolean, Offset = written.Offset };
            case GesSchemaTypeKind.Tag when written.Tag is { } tag:
                if (type.Tags is { } tags && Array.IndexOf(tags, tag) < 0) throw Error(Code.InvalidDefault, written.Offset, $"'#{tag}' is no tag of the field.");
                if (type.Max is { } max && System.Text.Encoding.UTF8.GetByteCount(tag) > max) throw Error(Code.InvalidDefault, written.Offset, $"'#{tag}' is longer than {max} bytes.");
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Tag, Name = tag, Offset = written.Offset };
            // A text literal fits the field's maximum in UTF-8 bytes; a dependent Text takes none, since its anchor decides it.
            case GesSchemaTypeKind.Text when written.Text is { } text && type.Anchor == GesSchemaAnchorKind.None:
                if (type.Max is { } longest && System.Text.Encoding.UTF8.GetByteCount(text) > longest)
                    throw Error(Code.InvalidDefault, written.Offset, $"The text default is longer than {longest} bytes.");
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Text, Name = text, Offset = written.Offset };
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal) && written.Text is { } iso:
                return TemporalDefault(type, iso, written.Offset);
            case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity when written.Value is { } value:
                var resolved = ResolveValue(value, type.Unit, type.Kind == GesSchemaTypeKind.Percentage, bound: false)!;
                GesSchemaBinder.CheckDefault(this, type.Constraints, resolved.Value, written.Offset, null);
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Number, Value = resolved.Value, Offset = written.Offset };
            case GesSchemaTypeKind.Reference when written.Record is not null:
                var record = new GesResolvedRecord();
                _records.Add((record, type.Reference!, written));
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Record, Record = record, Offset = written.Offset };
            case GesSchemaTypeKind.Map when written.Record is { Length: 0 }:
            case GesSchemaTypeKind.List when written.EmptyList:
                return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Empty, Offset = written.Offset };
            default:
                throw Error(Code.InvalidDefault, written.Offset, $"A {type.Kind} field takes no such default; a sibling field of its type can be one.");
        }
    }

    // A date and time default: a text in a form of the type within the field, kept as its canonical text.
    private GesResolvedDefault TemporalDefault(GesResolvedType type, string text, int offset)
    {
        var canonical = GesSchemaTemporal.Canonical(type.Kind, text) ?? throw Error(Code.InvalidDefault, offset, $"'{text}' is no text of a {type.Kind}.");
        long? lower = type.Constraints.Lower is { } from ? GesSchemaTemporal.Count(from.Value) : null;
        long? upper = type.Constraints.Upper is { } to ? GesSchemaTemporal.Count(to.Value) : null;
        if (type.Kind == GesSchemaTypeKind.Duration)
        {
            GesTemporalText.ReadDuration(canonical, out var months, out var days, out var milliseconds);
            if (GesSchemaTemporal.Breaks(type.DurationForm, lower, upper, months, days, milliseconds))
                throw Error(Code.InvalidDefault, offset, $"The default '{text}' lies outside the field's Duration.");
        }
        else if (GesSchemaTemporal.Read(type.Kind, canonical) is var count && (count < lower || count > upper))
            throw Error(Code.InvalidDefault, offset, "A default lies within the field's range.");

        return new GesResolvedDefault { Kind = GesSchemaDefaultKind.Text, Name = canonical, Temporal = type.Kind, Offset = offset };
    }

    internal void ResolveRecordDefaults()
    {
        foreach (var (record, schema, written) in _records)
        {
            try { record.Entries = ResolveRecord(schema, written); }
            catch (GesSchemaException error) { Report(error); }
        }
    }

    // The fields a record literal names, in the field order of its schema. Each name is a stored field, at most once, whose
    // value is checked as its own default would be; a required field it leaves out has a default or accepts nothing.
    private GesResolvedRecordEntry[] ResolveRecord(GesResolvedDeclaration schema, GesSchemaDefaultSyntax written)
    {
        var entries = written.Record!;
        var resolved = new GesResolvedDefault[schema.Declared.Length];
        foreach (var entry in entries)
        {
            var index = Array.FindIndex(schema.Declared, field => field.Name == entry.Name);
            if (index < 0) throw MissingField(schema, entry.Name, Code.InvalidDefault, entry.Offset, $"'{entry.Name}' is no stored field of '{schema.Name}'.");
            if (resolved[index] is not null) throw Error(Code.InvalidDefault, entry.Offset, $"The record literal names '{entry.Name}' twice.");
            var field = schema.Declared[index];
            var value = entry.Value;
            if (value.Value is { Name.Length: > 0 }) throw Error(Code.InvalidDefault, entry.Offset, "A record literal names no let, parameter or field.");
            if (field.Alternatives.Length != 1) throw Error(Code.InvalidDefault, entry.Offset, $"'{entry.Name}' is a union, which a record literal leaves out.");
            var type = field.Alternatives[0];
            if (type.Kind == GesSchemaTypeKind.Reference && value.Record is not null)
            {
                resolved[index] = new GesResolvedDefault { Kind = GesSchemaDefaultKind.Record, Record = new GesResolvedRecord { Entries = ResolveRecord(type.Reference!, value) }, Offset = entry.Offset };
                continue;
            }

            var takes = type.Kind switch
            {
                GesSchemaTypeKind.Boolean => value.Boolean is not null,
                GesSchemaTypeKind.Tag => value.Tag is not null,
                GesSchemaTypeKind.Text => value.Text is not null,
                GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity => value.Value is not null,
                var temporal when GesSchemaTypeNames.IsTemporal(temporal) => value.Text is not null,
                _ => false
            };
            if (!takes)
                throw Error(Code.InvalidDefault, entry.Offset, $"'{entry.Name}' is a {type.Kind} field, which takes no such value in a record literal.");
            resolved[index] = ResolveDefault(type, new GesSchemaDefaultSyntax { Value = value.Value, Boolean = value.Boolean, Tag = value.Tag, Text = value.Text, Offset = entry.Offset });
        }

        var result = new List<GesResolvedRecordEntry>();
        for (var index = 0; index < resolved.Length; index++)
        {
            var field = schema.Declared[index];
            if (resolved[index] is { } value) result.Add(new GesResolvedRecordEntry { Field = field, Value = value });
            else if (field is { Default: null, IsDefaultBroken: false } && field.Marker != GesSchemaFieldMarker.Optional && !Array.Exists(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing))
                throw Error(Code.InvalidDefault, written.Offset, $"The record literal leaves out '{field.Name}' of '{schema.Name}', which has no default.");
        }

        return result.ToArray();
    }

    // The element of a recursive List: the declaring schema alone, or a union of it and scalars, which hold no schema and no
    // elements, so that the recursion has one path and every alternative but one keeps its size at every level.
    private static bool SelfElement(GesResolvedType[] element, GesResolvedDeclaration owner)
    {
        var self = 0;
        foreach (var alternative in element)
        {
            if (alternative.Kind == GesSchemaTypeKind.Reference && alternative.Reference == owner) self++;
            else if (alternative.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.List or GesSchemaTypeKind.Dice or GesSchemaTypeKind.Poly || alternative.Reference is not null) return false;
        }

        return self == 1;
    }

    // `depth` stands only on a field's List of the schema that declares the field, which may then hold itself that many
    // levels deep; every other cycle stays an error.
    private void CheckDepth(GesSchemaTypeSyntax[] written, GesResolvedType[] resolved, GesResolvedDeclaration owner, bool top)
    {
        // The alternatives of a named union, which hold no depth, stand where its name is written.
        for (int index = 0, at = 0; index < written.Length; index++, at++)
        {
            if (NamedUnion(written[index]) is { } named)
            {
                at += _unions.Resolved(named.Name).Length - 1;
                continue;
            }

            var type = resolved[at];
            if (type.Depth > 0 && !(top && written.Length == 1 && type.Element is { } element && SelfElement(element, owner)))
                throw Error(Code.InvalidConstraint, written[index].DepthOffset, "depth stands on a field's List whose element is the schema that declares it, alone or as the one schema of a union of scalars.");
            if (type.Depth == 1) throw Error(Code.InvalidConstraint, written[index].DepthOffset, "A depth of 1 leaves the List always empty; it counts the records that nest, at least 2.");
            if (written[index].Element is { } elements) CheckDepth(elements, type.Element!, owner, top: false);
        }
    }

    // A let is a literal or a file constant. Its name differs from the fields and other lets of its schema and from the
    // parameters of its file, since a bound names either.
    private GesResolvedLet[] ResolveLets(GesResolvedDeclaration declaration, HashSet<string> names)
    {
        _lets.Clear();
        var written = declaration.Syntax.Lets;
        if (written.Length == 0) return [];
        var lets = new List<GesResolvedLet>(written.Length);
        foreach (var let in written)
        {
            try
            {
                if (!names.Add(let.Name)) throw Error(Code.DuplicateName, let.Offset, $"'{let.Name}' is declared twice in '{declaration.Name}'.");
                if (Parameters.ContainsKey(let.Name)) throw Error(Code.DuplicateName, let.Offset, $"'{let.Name}' is a parameter of this file.");
                var literal = Constant(let.Value);
                var kind = literal.IsPercent ? GesSchemaTypeKind.Percentage : literal.Unit != GesQuantityUnit.UnitNone ? GesSchemaTypeKind.Quantity : GesSchemaTypeKind.Number;
                var resolved = new GesResolvedLet { Name = let.Name, Kind = kind, Unit = literal.Unit, Value = literal.Value, Offset = let.Offset };
                resolved.Integer = GesSchemaBinder.CheckLet(this, resolved);
                lets.Add(resolved);
                _lets[let.Name] = resolved;
            }
            catch (GesSchemaException error)
            {
                declaration.AddPossible(let.Name);
                Report(error);
            }
        }

        return lets.ToArray();
    }

    // The literal a value is, its own or that of the constant it names.
    private GesSchemaValueSyntax Constant(GesSchemaValueSyntax value)
        => value.Constant.Length == 0 ? value : _constants.TryGetValue(value.Constant, out var literal) ? literal
            : throw Missing(GesMissing.Name, value.Constant, Code.UnknownName, value.Offset, $"Constant '${value.Constant}' is neither declared in this file nor shared.");

    private GesResolvedField ResolveField(GesSchemaFieldSyntax field, int index, GesSchemaKind owner, Dictionary<string, GesResolvedDeclaration> all)
    {
        var alternatives = ResolveUnion(field.Alternatives, all, parts: true);
        if (field.Marker == GesSchemaFieldMarker.Key)
        {
            var first = alternatives[0];
            var keyable = (first.Constraints.Integer || first.Kind is GesSchemaTypeKind.Tag or GesSchemaTypeKind.Text) && first.Anchor == GesSchemaAnchorKind.None;
            if (owner != GesSchemaKind.Schema || alternatives.Length != 1 || !keyable || first.Constraints.Delta is not null)
                throw Error(Code.InvalidKey, field.Offset, "A key is the first field of a schema, an integer, a Tag or a Text, without delta within or a union.");
        }

        if (field.Marker == GesSchemaFieldMarker.Optional && alternatives.Length > 1 && Array.Exists(alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing))
            throw Error(Code.InvalidUnion, field.Offset, "A union with Nothing already holds an absent value; it is not optional as well.");
        CheckBlock(field, alternatives);
        return new GesResolvedField { Name = field.Name, Unlabeled = field.Unlabeled, Alternatives = alternatives, Marker = field.Marker, Block = field.Block, BlockOffset = field.BlockOffset, Offset = field.Offset, Scope = this };
    }

    // The type a block marker needs: `block word` a closed Tag without the literal words, `block body` a single List.
    private void CheckBlock(GesSchemaFieldSyntax field, GesResolvedType[] alternatives)
    {
        if (field.Block == GesSchemaBlockPart.Word)
        {
            if (alternatives is not [{ Kind: GesSchemaTypeKind.Tag, Tags: { } tags }])
                throw Error(Code.InvalidBlock, field.BlockOffset, "A block word is a closed Tag: :Tag(#a, ...), a tag set or a named type of one of these.");
            foreach (var tag in tags)
                if (tag is "true" or "false" or "nothing")
                    throw Error(Code.InvalidBlock, field.BlockOffset, $"'#{tag}' cannot be a head word, since '{tag}' keeps its literal meaning in a document.");
        }
        else if (field.Block == GesSchemaBlockPart.Body && alternatives is not [{ Kind: GesSchemaTypeKind.List }])
        {
            throw Error(Code.InvalidBlock, field.BlockOffset, "A block body is a single :List(...).");
        }
    }

    // A schema has a block form when its composed fields carry exactly one `block word`; `block value` and `block body` stand
    // at most once each and only beside it. Its head words are the word field's tags. An error from composition alone stands
    // at the `with`.
    private void ComposeBlock(GesResolvedDeclaration declaration, List<GesResolvedField> fields, List<int> origins)
    {
        var first = new int[4];
        GesResolvedField? word = null;
        var lone = -1;
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            if (field.Block == GesSchemaBlockPart.None) continue;
            var offset = origins[index] >= 0 ? origins[index] : field.BlockOffset;
            var part = (int)field.Block;
            if (first[part]++ > 0)
                throw Error(Code.InvalidBlock, offset, $"'{declaration.Name}' already has a field marked 'block {PartName(field.Block)}'.");
            if (field.Block == GesSchemaBlockPart.Word) word = field;
            else if (lone < 0) lone = index;
        }

        if (word is null && lone >= 0 && !declaration.IsIncomplete)
            throw Error(Code.InvalidBlock, origins[lone] >= 0 ? origins[lone] : fields[lone].BlockOffset,
                $"'{declaration.Name}' has no field marked 'block word', so it has no block form for 'block {PartName(fields[lone].Block)}'.");
        declaration.HeadWords = word?.Alternatives[0].Tags;
    }

    internal static string PartName(GesSchemaBlockPart part) => part switch
    {
        GesSchemaBlockPart.Word => "word",
        GesSchemaBlockPart.Value => "value",
        GesSchemaBlockPart.Body => "body",
        _ => ""
    };

    // Two block-form alternatives of one union share no head word, so a block's head chooses among them; checked for every
    // union of the set's fields, List elements and Map values once every schema is composed, in the file that declares the
    // field.
    internal void CheckBlockUnions(GesResolvedType[] alternatives)
    {
        try { CheckBlockUnion(alternatives); }
        catch (GesSchemaException error) { Report(error); }
    }

    private void CheckBlockUnion(GesResolvedType[] alternatives)
    {
        if (alternatives.Length > 1)
        {
            var words = new HashSet<string>(StringComparer.Ordinal);
            foreach (var alternative in alternatives)
            {
                if (alternative.Kind != GesSchemaTypeKind.Reference || alternative.Reference?.HeadWords is not { } heads) continue;
                foreach (var head in heads)
                    if (words.Contains(head))
                        throw Error(Code.InvalidUnion, alternative.Offset, $"Two block forms of a union share the head word '{head}'; a block's head chooses among them.");
                foreach (var head in heads) words.Add(head);
            }
        }

        foreach (var alternative in alternatives)
            if (alternative.Element is { } element) CheckBlockUnion(element);
    }

    // The type name that tells union alternatives apart (specs/Schemas.md#rules): for a Quantity with its unit, and a named tag
    // set is a Tag. `@Name` and `@Name~` share their name, so one union never holds both. A document checks the types its
    // dependent alternatives select by the same name.
    internal static string AlternativeKey(GesResolvedType type) => type.Kind switch
    {
        GesSchemaTypeKind.Reference or GesSchemaTypeKind.External => ":" + type.ReferenceName,
        GesSchemaTypeKind.Handle => "@" + type.ReferenceName,
        _ => GesSchemaType.AlternativeTypeName(type.Kind, "", type.Unit, true)
    };

    // The key of an alternative in an extension or external declaration, which nothing encodes: every type with a unit is told
    // apart by it, and the word `unit` is one of its own.
    private static string InterfaceKey(GesResolvedType type)
    {
        if (type.Kind is not (GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc)) return AlternativeKey(type);
        return type.FreeUnit ? type.Kind + "(unit)" : type.Unit == GesQuantityUnit.UnitNone ? type.Kind.ToString() : type.Kind + "(" + type.Unit.ToTypeName() + ")";
    }

    // The declaration of a named union that a written alternative names, or null.
    private GesSchemaDeclarationSyntax? NamedUnion(GesSchemaTypeSyntax type)
        => type.Kind == GesSchemaTypeKind.Reference && _tagSets.TryGetValue(type.Name, out var named) && named.Kind == GesSchemaDeclarationKind.Union ? named : null;

    // A named union stands for its alternatives written in place, which keep its name when it stands alone. Each alternative
    // is checked against those before it as soon as it is resolved.
    private GesResolvedType[] ResolveUnion(GesSchemaTypeSyntax[] alternatives, Dictionary<string, GesResolvedDeclaration> all, bool parts = false)
    {
        var result = new List<GesResolvedType>(alternatives.Length);
        var labelOffsets = new List<int>(alternatives.Length);
        // A named type of one alternative is that type written in place, not a union.
        var union = alternatives.Length > 1 || NamedUnion(alternatives[0]) is { } only && _unions.Resolve(only.Name, all).Length > 1;
        if (!parts || alternatives.Length == 1)
        {
            foreach (var alternative in alternatives) AddAlternative(alternative, alternatives.Length == 1, union, all, result, labelOffsets);
        }
        else
        {
            // Each alternative is a part of its own, and the union is judged only as a whole.
            var isBroken = false;
            foreach (var alternative in alternatives)
            {
                try { AddAlternative(alternative, false, union, all, result, labelOffsets); }
                catch (GesSchemaException error)
                {
                    Report(error);
                    isBroken = true;
                }
            }

            if (isBroken) throw GesSchemaException.Hidden();
        }

        if (!union)
        {
            if (!_inNamedUnion) CheckFailureAlternative(result[0]);
            return result.ToArray();
        }

        CheckAlternatives(result, labelOffsets);
        return result.ToArray();
    }

    // Adds what one written alternative stands for: its type, or the alternatives of the named union it names.
    private void AddAlternative(GesSchemaTypeSyntax alternative, bool isLone, bool union, Dictionary<string, GesResolvedDeclaration> all, List<GesResolvedType> result, List<int> labelOffsets)
    {
        var start = result.Count;
        if (NamedUnion(alternative) is { } named)
        {
            var namedTypes = _unions.Resolve(named.Name, all);
            // A named type of one alternative stands where its type does and takes a label like it.
            if (alternative.Label.Length > 0 && namedTypes.Length > 1)
                throw Error(Code.InvalidUnion, alternative.LabelOffset, $"':{named.Name}' is a named union; its alternatives keep their own labels.");
            foreach (var type in namedTypes)
            {
                var copy = Relocate(type, alternative.Offset);
                copy.Union = isLone && namedTypes.Length > 1 ? named.Name : "";
                if (namedTypes.Length == 1) copy.Named = named.Name;
                result.Add(copy);
                labelOffsets.Add(alternative.Label.Length > 0 ? alternative.LabelOffset : alternative.Offset);
                if (alternative.Label.Length > 0)
                {
                    if (!union) throw Error(Code.InvalidUnion, alternative.LabelOffset, "A label names an alternative of a union.");
                    if (copy.Kind is GesSchemaTypeKind.Nothing or GesSchemaTypeKind.Failure) throw Error(Code.InvalidUnion, alternative.LabelOffset, $"A :{copy.Kind} alternative holds no value to label.");
                    copy.Label = alternative.Label;
                }
            }
        }
        else
        {
            var type = ResolveType(alternative, all);
            result.Add(type);
            labelOffsets.Add(alternative.LabelOffset);
            if (alternative.Label.Length > 0)
            {
                if (!union) throw Error(Code.InvalidUnion, alternative.LabelOffset, "A label names an alternative of a union.");
                if (type.Kind is GesSchemaTypeKind.Nothing or GesSchemaTypeKind.Failure) throw Error(Code.InvalidUnion, alternative.LabelOffset, $"A :{type.Kind} alternative holds no value to label.");
                type.Label = alternative.Label;
            }
        }

        if (!union) return;
        for (var index = start; index < result.Count; index++)
        {
            if (result[index].Constraints.Delta is not null) throw Error(Code.InvalidUnion, result[index].Offset, "A union alternative has no delta within.");
        }
    }

    // What the alternatives of a union must be together: each of another type and with another name.
    private void CheckAlternatives(List<GesResolvedType> result, List<int> labelOffsets)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in result)
        {
            if (!seen.Add(_inInterface ? InterfaceKey(type) : AlternativeKey(type)))
                throw type.Kind == GesSchemaTypeKind.Handle
                    && result.Exists(other => other != type && other.Kind == GesSchemaTypeKind.Handle && other.Handle == type.Handle && other.Projection != type.Projection)
                    ? Error(Code.InvalidProjection, type.Offset, $"A union holds '@{type.ReferenceName}' with two projections or with and without one.")
                    : result.Exists(other => other.Anchor != GesSchemaAnchorKind.None && other.Kind == type.Kind)
                    ? Error(Code.InvalidUnion, type.Offset, $"A union repeats the type name {type.Kind}; to tell its values apart, give each its own schema with one field, such as [text: \"Pressure\"] and [path: fault.text].")
                    : type.Kind == GesSchemaTypeKind.Quantity
                    ? Error(Code.InvalidUnion, type.Offset, "A union repeats a Quantity of the same unit; only a unit distinguishes Quantity alternatives.")
                    : _inInterface ? Error(Code.InvalidUnion, type.Offset, "A union repeats a type name with the same unit.")
                    : Error(Code.InvalidUnion, type.Offset, "A union repeats a type name; only a Quantity's unit distinguishes alternatives of one type.");
        }

        // Generated code names an alternative after its label or its type, a Quantity beside another after its unit, so all
        // must stay apart; in an extension or external declaration every unit does.
        var quantities = 0;
        foreach (var alternative in result)
            if (alternative.Kind == GesSchemaTypeKind.Quantity) quantities++;
        var byUnit = quantities > 1;
        var labels = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < result.Count; index++)
        {
            var type = result[index];
            var given = _inInterface ? type.Label : GesSchemaType.AlternativeLabel(type.Label, type.Kind, type.Unit, byUnit);
            var label = given.Length > 0 ? char.ToUpperInvariant(given[0]) + given.Substring(1)
                : type.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.Handle or GesSchemaTypeKind.External ? type.ReferenceName
                : _inInterface ? InterfaceKey(type) : type.Kind.ToString();
            if (!labels.Add(label)) throw Error(Code.DuplicateName, type.Label.Length > 0 ? labelOffsets[index] : type.Offset, $"Two alternatives are both named '{label}'.");
        }
    }

    // Resolves a named type in the file that declares it, without the lets of a schema. Its alternatives are one or more,
    // hold no List with depth and name no let or parameter, since they belong to no schema and no file of their own.
    internal GesResolvedType[] ResolveNamedUnion(GesSchemaDeclarationSyntax syntax, Dictionary<string, GesResolvedDeclaration> all)
    {
        var lets = _lets;
        var inNamedUnion = _inNamedUnion;
        _lets = new Dictionary<string, GesResolvedLet>(StringComparer.Ordinal);
        _inNamedUnion = true;
        try
        {
            var types = ResolveUnion(syntax.Union, all, parts: true);
            foreach (var type in types)
            {
                CheckNamed(type);
                type.Union = "";
            }

            return types;
        }
        finally
        {
            _lets = lets;
            _inNamedUnion = inNamedUnion;
        }
    }

    private void CheckNamed(GesResolvedType type)
    {
        if (type.Depth > 0) throw Error(Code.InvalidConstraint, type.Offset, "A named type holds no List with depth; depth stands on a field's List of the schema that declares it.");
        if (type.Element is [{ } lone]) CheckFailureAlternative(lone);
        foreach (var element in type.Element ?? []) CheckNamed(element);
    }

    // A failure is an outcome beside others, so it stands only in a union; a named type may hold one alone for use in a union.
    private void CheckFailureAlternative(GesResolvedType type)
    {
        if (type.Kind == GesSchemaTypeKind.Failure)
            throw Error(Code.InvalidUnion, type.Offset, "A :Failure stands only as an alternative of a union, such as :Path | :Failure(#noPath).");
    }

    // A copy of a named union's alternative where a field uses it, at whose position the errors of binding the field stand.
    private static GesResolvedType Relocate(GesResolvedType type, int offset) => new()
    {
        Kind = type.Kind,
        Unit = type.Unit,
        Tags = type.Tags,
        Max = type.Max,
        Untrimmed = type.Untrimmed,
        Exact = type.Exact,
        IdForm = type.IdForm,
        Element = type.Element is { } element ? Array.ConvertAll(element, item => Relocate(item, offset)) : null,
        Details = type.Details is { } details ? Array.ConvertAll(details, item => Relocate(item, offset)) : null,
        Depth = type.Depth,
        Constraints = Relocate(type.Constraints, offset),
        DurationForm = type.DurationForm,
        Axes = type.Axes is { } axes ? Array.ConvertAll(axes, axis => new GesResolvedAxis { Axis = axis.Axis, Constraints = Relocate(axis.Constraints, offset) }) : null,
        Reference = type.Reference,
        Handle = type.Handle,
        Versioned = type.Versioned,
        Projection = type.Projection,
        Within = type.Within,
        ReferenceName = type.ReferenceName,
        TagSet = type.TagSet,
        Label = type.Label,
        Union = type.Union,
        Named = type.Named,
        Bound = type.Bound,
        BoundHandle = type.BoundHandle,
        BoundSchema = type.BoundSchema,
        BoundNamed = type.BoundNamed,
        Anchor = type.Anchor,
        AnchorName = type.AnchorName,
        AnchorOffset = offset,
        Roots = type.Roots,
        RootOffsets = Array.ConvertAll(type.RootOffsets, _ => offset),
        Relative = type.Relative,
        RelativeTo = type.RelativeTo,
        RelativeToOffset = offset,
        Enclosing = type.Enclosing,
        EnclosingOffset = offset,
        EnclosingTag = type.EnclosingTag,
        EnclosingTagOffset = offset,
        TagStarts = Array.ConvertAll(type.TagStarts, start => new GesResolvedTagStart { Tag = start.Tag, Offset = offset, Type = start.Type, Start = start.Start }),
        TagClause = type.TagClause,
        OrFirst = type.OrFirst,
        When = type.When,
        WhenOffset = offset,
        WhenTags = Array.ConvertAll(type.WhenTags, tag => tag with { Offset = offset }),
        EntryList = type.EntryList?.At(offset),
        Offset = offset
    };

    private static GesResolvedType Named(GesResolvedType type, string name)
    {
        type.Named = name;
        return type;
    }

    private static GesResolvedConstraints Relocate(GesResolvedConstraints constraints, int offset) => new()
    {
        Integer = constraints.Integer,
        Wrapping = constraints.Wrapping,
        Lower = Relocate(constraints.Lower, offset),
        Upper = Relocate(constraints.Upper, offset),
        Step = Relocate(constraints.Step, offset),
        Delta = Relocate(constraints.Delta, offset)
    };

    private static GesResolvedValue? Relocate(GesResolvedValue? value, int offset)
        => value is null ? null : new GesResolvedValue { Value = value.Value, Parameter = value.Parameter, Offset = offset };

    // `@Name(:P)` names a projection that narrows the state of a handle type without a root. Narrowing follows the declared sources by name, since projections are composed only later.
    private GesResolvedDeclaration HandleProjection(GesResolvedHandle handle, GesSchemaTypeSyntax type, Dictionary<string, GesResolvedDeclaration> all)
    {
        if (handle.Syntax.Root.Length > 0)
            throw Error(Code.InvalidProjection, type.ProjectionOffset, $"'@{type.Name}' has a root; a projection reads a handle type without one.");
        if (handle.IsStateBroken) throw GesSchemaException.Hidden();
        if (handle.State is null)
            throw Error(Code.InvalidProjection, type.ProjectionOffset, $"'@{type.Name}' has no state, which a projection could read.");
        RefuseExternal(type.Projection, type.ProjectionOffset);
        if (!all.TryGetValue(type.Projection, out var projection) || !projection.IsProjection)
            throw Missing(GesMissing.Type, type.Projection, Code.InvalidProjection, type.ProjectionOffset, $"':{type.Projection}' is no declared projection.");
        var source = projection;
        for (var steps = 0; source.IsProjection; steps++)
        {
            // A source that is missing or leads back is reported there.
            if (!all.TryGetValue(source.Syntax.State, out var next) || steps > all.Count) throw GesSchemaException.Hidden();
            source = next;
            if (source == handle.State) return projection;
        }

        throw Error(Code.InvalidProjection, type.ProjectionOffset, $"':{type.Projection}' is no projection of '@{type.Name}', whose state is ':{handle.State.Name}'.");
    }

    // `@Name in :P` names a projection of the handle type that has a rule, its own or that of a projection it selects from. Like
    // the sources, the rules are read as written, since projections are composed only later.
    private GesResolvedDeclaration HandleWithin(GesResolvedHandle handle, GesSchemaTypeSyntax type, Dictionary<string, GesResolvedDeclaration> all)
    {
        RefuseExternal(type.Within, type.WithinOffset);
        if (handle.IsStateBroken) throw GesSchemaException.Hidden();
        if (!all.TryGetValue(type.Within, out var projection) || projection.Kind != GesSchemaKind.Schema)
        {
            if (!_tagSets.ContainsKey(type.Within)) throw Missing(GesMissing.Type, type.Within, Code.UnknownName, type.WithinOffset, $"Projection ':{type.Within}' is not declared.");
        }
        else if (handle.State is { } state)
        {
            var (filtered, isOpen) = (false, false);
            var source = projection;
            for (var steps = 0; source.IsProjection; steps++)
            {
                filtered |= source.Syntax.Filter is not null;
                // What could not be read of a projection may be its rule.
                isOpen |= source.Syntax.IsIncomplete;
                if (!all.TryGetValue(source.Syntax.State, out var next) || steps > all.Count) throw GesSchemaException.Hidden();
                source = next;
                if (source != state) continue;
                if (filtered) return projection;
                if (isOpen) throw GesSchemaException.Hidden();
                break;
            }
        }

        throw Mismatch(type.Within, Code.InvalidProjection, type.WithinOffset, $"':{type.Within}' is no filtered projection of '@{type.Name}', whose rule an entry could pass.");
    }

    private GesResolvedType ResolveType(GesSchemaTypeSyntax type, Dictionary<string, GesResolvedDeclaration> all)
    {
        if (type.Kind == GesSchemaTypeKind.Handle)
        {
            var handle = Handle(type.Name, type.Offset);
            if (type.Versioned && handle is { Attached: true, IsRootBroken: true }) throw GesSchemaException.Hidden();
            if (type.Versioned && !handle.Versioned)
                throw Error(Code.InvalidHandle, type.Offset, $"'@{type.Name}' has no version, so '@{type.Name}~' does not exist.");
            var projection = type.Projection.Length > 0 ? HandleProjection(handle, type, all) : null;
            return new GesResolvedType
            {
                Kind = GesSchemaTypeKind.Handle,
                Handle = handle,
                Versioned = type.Versioned,
                Projection = projection,
                Within = type.Within.Length > 0 ? HandleWithin(handle, type, all) : null,
                ReferenceName = type.Name,
                When = type.When,
                WhenOffset = type.WhenOffset,
                WhenTags = WhenTags(type.WhenTags),
                Offset = type.Offset
            };
        }

        if (GesSchemaTypeNames.IsTemporal(type.Kind)) return ResolveTemporal(type);

        // A named tag set stands for a Tag with its members; only its name differs, which belongs to no hash.
        if (type.Kind == GesSchemaTypeKind.Reference && _tagSets.TryGetValue(type.Name, out var tagSet))
            return tagSet.IsBroken || tagSet.IsIncomplete ? throw GesSchemaException.Hidden()
                : tagSet.Kind != GesSchemaDeclarationKind.Union ? new GesResolvedType { Kind = GesSchemaTypeKind.Tag, Tags = tagSet.Tags, TagSet = tagSet.Name, Offset = type.Offset }
                // A named type of one alternative stands wherever that type does, one of several only where a union does.
                : _unions.Resolve(type.Name, all) is { Length: 1 } single ? Named(Relocate(single[0], type.Offset), type.Name)
                : throw Error(Code.InvalidUnion, type.Offset, $"':{type.Name}' is a named type of several alternatives, which stands only where a union does.");
        if (type.Kind == GesSchemaTypeKind.Reference)
        {
            if (_inInterface && _externals.ByName.TryGetValue(type.Name, out var external))
                return new GesResolvedType { Kind = GesSchemaTypeKind.External, External = external, ReferenceName = type.Name, Offset = type.Offset };
            RefuseExternal(type.Name, type.Offset);
        }

        GesResolvedDeclaration? reference = null;
        if (type.Kind == GesSchemaTypeKind.Reference && (!all.TryGetValue(type.Name, out reference) || reference.Kind != GesSchemaKind.Schema))
            throw Missing(GesMissing.Type, type.Name, Code.UnknownName, type.Offset, $"Schema '{type.Name}' is not declared.");
        if (reference is { Abstract: true }) throw Error(Code.InvalidAbstract, type.Offset, $"'{type.Name}' is abstract; only 'with' takes its fields.");
        if (type.Details.Length > 0)
        {
            RefuseExternal(type.Details, type.DetailsOffset);
            if (!all.TryGetValue(type.Details, out reference) || reference.Kind != GesSchemaKind.Schema)
                throw Missing(GesMissing.Type, type.Details, Code.UnknownName, type.DetailsOffset, $"Schema '{type.Details}' is not declared; the details of a :Failure are a schema.");
            if (reference.Abstract) throw Error(Code.InvalidAbstract, type.DetailsOffset, $"'{type.Details}' is abstract; only 'with' takes its fields.");
        }

        if (type.Tags is { } tags)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tag in tags)
                if (!seen.Add(tag)) throw Error(Code.DuplicateName, type.Offset, $"Tag '#{tag}' is listed twice.");
            if (type.Kind == GesSchemaTypeKind.Flags && tags.Length > GesSchemaSet.MaximumFlagCount)
                throw Error(Code.TooWide, type.Offset, $"Flags have at most {GesSchemaSet.MaximumFlagCount} members.");
        }

        var max = type.MaxName.Length > 0 ? LetMax(type) : type.Max;
        if (max is <= 0) throw Error(Code.InvalidConstraint, type.Offset, "A maximum is positive.");
        if (type.Exact && type.Depth > 0) throw Error(Code.InvalidConstraint, type.DepthOffset, "A fixed List takes no depth.");
        if (type.Kind == GesSchemaTypeKind.Dice && (type.Constraints.Integer || type.Constraints.Wrapping || type.Constraints.Step is not null || type.Constraints.Delta is not null))
            throw Error(Code.InvalidConstraint, type.Offset, "A Dice has only a range.");
        GesResolvedAxis[]? axes = null;
        if (type.Axes is { } written)
        {
            axes = new GesResolvedAxis[written.Length];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < axes.Length; index++)
            {
                if (!seen.Add(written[index].Axis)) throw Error(Code.DuplicateName, written[index].Offset, $"Axis '{written[index].Axis}' is declared twice.");
                axes[index] = new GesResolvedAxis { Axis = written[index].Axis, Constraints = ResolveConstraints(written[index].Constraints, type.Unit, false, written[index].Offset) };
            }

            Array.Sort(axes, (left, right) => GesResolvedAxis.Order(left.Axis).CompareTo(GesResolvedAxis.Order(right.Axis)));
        }

        var constraints = ResolveConstraints(type.Constraints, type.Unit, type.Kind == GesSchemaTypeKind.Percentage, type.Offset);
        if (type.Kind == GesSchemaTypeKind.Dice) GesSchemaBinder.CheckDice(this, constraints, type.Offset, null);
        // `:Type of :Name` names a schema or, in the same data namespace, a named type or a tag set.
        var boundNamed = type.Kind == GesSchemaTypeKind.Type && type.Bound == GesSchemaTypeBound.Schema && (IsNamedType(type.BoundName) || TagSetNamed(type.BoundName) is not null)
            ? type.BoundName
            : "";
        return new GesResolvedType
        {
            Kind = type.Kind,
            Unit = type.Unit,
            FreeUnit = type.FreeUnit,
            Tags = type.Tags,
            Max = max,
            Untrimmed = type.Untrimmed,
            Exact = type.Exact,
            Element = type.Element is { } element ? ResolveUnion(element, all) : null,
            Depth = type.Depth,
            Constraints = constraints,
            Axes = axes,
            Reference = reference,
            ReferenceName = type.Details.Length > 0 ? type.Details : type.Name,
            Details = type.Details.Length > 0 ? [new GesResolvedType { Kind = GesSchemaTypeKind.Reference, Reference = reference, ReferenceName = type.Details, Offset = type.DetailsOffset }] : null,
            Handle = type.Key.Length > 0 ? Handle(type.Key, type.KeyOffset) : null,
            Bound = boundNamed.Length > 0 ? GesSchemaTypeBound.Named : type.Bound,
            BoundHandle = type.Kind == GesSchemaTypeKind.Type && type.Bound == GesSchemaTypeBound.Handle && type.BoundName.Length > 0 ? Handle(type.BoundName, type.BoundOffset) : null,
            BoundSchema = type.Kind == GesSchemaTypeKind.Type && type.Bound == GesSchemaTypeBound.Schema && type.BoundName.Length > 0 && boundNamed.Length == 0 ? BoundSchema(type, all) : null,
            BoundNamed = boundNamed,
            Anchor = type.Anchor,
            AnchorName = type.AnchorName,
            AnchorOffset = type.AnchorOffset,
            Roots = type.Roots,
            RootOffsets = type.RootOffsets,
            Relative = type.Relative,
            RelativeTo = type.RelativeTo,
            RelativeToOffset = type.RelativeToOffset,
            Enclosing = type.Enclosing,
            EnclosingOffset = type.EnclosingOffset,
            EnclosingTag = type.EnclosingTag,
            EnclosingTagOffset = type.EnclosingTagOffset,
            TagStarts = type.TagStarts.Length > 0 ? TagStarts(type.TagStarts, all) : [],
            TagClause = type.TagStarts.Length > 0 ? new GesTagClause() : null,
            OrFirst = type.OrFirst,
            When = type.When,
            WhenOffset = type.WhenOffset,
            WhenTags = WhenTags(type.WhenTags),
            EntryList = type.EntryList,
            Offset = type.Offset
        };
    }

    // A date and time type with its ISO text bounds as counts: each in a form of the type, within its range, the lower below the
    // upper; only an exact Duration takes a range, of its milliseconds (specs/Schemas.md#date-and-time).
    private GesResolvedType ResolveTemporal(GesSchemaTypeSyntax type)
    {
        GesResolvedValue? lower = null;
        GesResolvedValue? upper = null;
        if (type.Constraints.Lower is { } from)
        {
            if (type.Kind == GesSchemaTypeKind.Duration && type.DurationForm != GesSchemaDurationForm.Exact)
                throw Error(Code.InvalidRange, from.Offset, "Only an exact Duration has a range: :Duration exact between 'from' and 'to'.");
            lower = TemporalBound(type.Kind, from);
            upper = TemporalBound(type.Kind, type.Constraints.Upper!);
            if (GesSchemaTemporal.Count(lower.Value) >= GesSchemaTemporal.Count(upper.Value)) throw Error(Code.InvalidRange, from.Offset, "A lower bound is below its upper bound.");
        }

        return new GesResolvedType { Kind = type.Kind, DurationForm = type.DurationForm, Constraints = new GesResolvedConstraints { Lower = lower, Upper = upper }, Offset = type.Offset };
    }

    private GesResolvedValue TemporalBound(GesSchemaTypeKind kind, GesSchemaValueSyntax bound)
    {
        var name = kind == GesSchemaTypeKind.Duration ? "an exact Duration" : "a " + kind;
        if (bound.Quoted is not { } text) throw Error(Code.InvalidBound, bound.Offset, $"A bound of {name} is its ISO text in quotes, such as '{GesSchemaTemporal.Write(kind, kind == GesSchemaTypeKind.Duration ? 0 : GesSchemaTemporal.Lower(kind))}'.");
        if (GesSchemaTemporal.Read(kind, text) is not { } count) throw Error(Code.InvalidBound, bound.Offset, $"'{text}' is no text of {name}.");
        return new GesResolvedValue { Value = new GesSchemaDecimal(count, 0), Offset = bound.Offset };
    }

    // The tags of a `when` clause in written order, each once.
    private GesSchemaWhenTagSyntax[] WhenTags(GesSchemaWhenTagSyntax[] written)
    {
        for (var index = 0; index < written.Length; index++)
            for (var earlier = 0; earlier < index; earlier++)
                if (written[earlier].Tag == written[index].Tag) throw Error(Code.InvalidAnchor, written[index].Offset, $"Tag '#{written[index].Tag}' is listed twice.");
        return written;
    }

    // The pairs of an enclosing tag clause in written order: each tag once, each type a schema or a List of one schema, whose
    // element the path then starts in (specs/Schemas.md#dependent-fields).
    private GesResolvedTagStart[] TagStarts(GesSchemaTagStartSyntax[] written, Dictionary<string, GesResolvedDeclaration> all)
    {
        var starts = new GesResolvedTagStart[written.Length];
        for (var index = 0; index < written.Length; index++)
        {
            var pair = written[index];
            var type = ResolveType(pair.Type, all);
            for (var earlier = 0; earlier < index; earlier++)
                if (starts[earlier].Tag == pair.Tag) throw Error(Code.InvalidAnchor, pair.Offset, $"Tag '#{pair.Tag}' is listed twice.");
            var start = type switch
            {
                { Kind: GesSchemaTypeKind.Reference, Reference: { } schema } => schema,
                { Kind: GesSchemaTypeKind.List, Depth: 0, Anchor: GesSchemaAnchorKind.None, Element: [{ Kind: GesSchemaTypeKind.Reference, Reference: { } element }] } => element,
                _ => throw Error(Code.InvalidAnchor, pair.Type.Offset, $"'#{pair.Tag}' starts no record: its type is no schema and no List of one schema.")
            };
            starts[index] = new GesResolvedTagStart { Tag = pair.Tag, Offset = pair.Offset, Type = type, Start = start };
        }

        return starts;
    }

    // The schema `:Type of :Name` names where it names no named type or tag set; a message or network is neither.
    private GesResolvedDeclaration BoundSchema(GesSchemaTypeSyntax type, Dictionary<string, GesResolvedDeclaration> all)
    {
        RefuseExternal(type.BoundName, type.BoundOffset);
        return all.TryGetValue(type.BoundName, out var schema) && schema.Kind == GesSchemaKind.Schema ? schema
            : throw Missing(GesMissing.Type, type.BoundName, Code.UnknownName, type.BoundOffset, $"Schema or named type '{type.BoundName}' is not declared.");
    }

    // Whether a name is a named type, `type :Name as ...`, rather than a tag set or another declaration.
    private bool IsNamedType(string name) => name.Length > 0 && _tagSets.TryGetValue(name, out var named) && named.Kind == GesSchemaDeclarationKind.Union;

    // The alternatives of a named type of the set, as a type value names it; null for any other name. Every named type is
    // resolved once the set is read.
    internal GesResolvedType[]? NamedType(string name) => IsNamedType(name) ? _unions.Resolved(name) : null;

    // The Tag a tag set of the set stands for, as a type value names it; null for any other name.
    internal GesResolvedType? TagSetNamed(string name)
        => name.Length > 0 && _tagSets.TryGetValue(name, out var tagSet) && tagSet.Kind != GesSchemaDeclarationKind.Union
            ? new GesResolvedType { Kind = GesSchemaTypeKind.Tag, Tags = tagSet.Tags, TagSet = tagSet.Name }
            : null;

    // A named union belongs to no schema and is the same for every file that uses it, so it names no let and no parameter.
    private GesSchemaException NamedUnionValue(string name, int offset)
        => Error(Code.InvalidUnion, offset, $"A named type's values are literals or constants, never a name such as '{name}'.");

    // A maximum that names a let takes its whole unitless value, which has at most 12 digits like a written one.
    private long LetMax(GesSchemaTypeSyntax type)
    {
        if (_inNamedUnion) throw NamedUnionValue(type.MaxName, type.MaxOffset);
        if (!_lets.TryGetValue(type.MaxName, out var let)) throw MissingField(_holder, type.MaxName, Code.UnknownName, type.MaxOffset, $"'{type.MaxName}' is no let of this schema.");
        if (let.Kind != GesSchemaTypeKind.Number) throw Error(Code.UnitMismatch, type.MaxOffset, $"Let '{type.MaxName}' has a unit; a maximum is a whole number.");
        if (!let.Integer || let.Value.Significand <= 0 || let.Value.Exponent + Digits(let.Value.Significand) > 12)
            throw Error(Code.InvalidConstraint, type.MaxOffset, $"Let '{type.MaxName}' is no positive whole number of at most 12 digits.");
        var value = let.Value.Significand;
        for (var exponent = 0; exponent < let.Value.Exponent; exponent++) value *= 10;
        return value;
    }

    // The decimal digits of a value without its sign; the smallest Int64 has no positive counterpart.
    private static int Digits(long value)
    {
        var digits = 1;
        while (value is >= 10 or <= -10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }

    private GesResolvedConstraints ResolveConstraints(GesSchemaConstraintsSyntax constraints, GesQuantityUnit unit, bool percentage, int offset)
    {
        if (constraints.Integer && percentage) throw Error(Code.InvalidConstraint, offset, "A Percentage is not an integer.");
        if (constraints.Integer && constraints.Step is not null) throw Error(Code.InvalidConstraint, offset, "An integer field has no step.");
        if (constraints.Step is not null && constraints.Lower is null) throw Error(Code.InvalidConstraint, offset, "A step requires a range.");
        if (constraints.Delta is not null && constraints.Lower is null) throw Error(Code.InvalidConstraint, offset, "A delta range requires a range.");
        if (constraints.Delta is not null && !constraints.Integer && constraints.Step is null) throw Error(Code.InvalidConstraint, offset, "A delta range requires a step or integer.");
        var resolved = new GesResolvedConstraints
        {
            Integer = constraints.Integer,
            Wrapping = constraints.Wrapping,
            Lower = ResolveValue(constraints.Lower, unit, percentage, bound: true),
            Upper = ResolveValue(constraints.Upper, unit, percentage, bound: true),
            Step = ResolveValue(constraints.Step, unit, percentage, bound: false),
            Delta = ResolveValue(constraints.Delta, unit, percentage, bound: false)
        };
        GesSchemaBinder.CheckLiterals(this, resolved);
        return resolved;
    }

    // A name is a let of the schema and, only in a bound, a parameter of the file; a let is replaced by its value.
    private GesResolvedValue? ResolveValue(GesSchemaValueSyntax? value, GesQuantityUnit unit, bool percentage, bool bound)
    {
        if (value is null) return null;
        if (value.Name.Length > 0)
        {
            if (_inNamedUnion) throw NamedUnionValue(value.Name, value.Offset);
            if (_lets.TryGetValue(value.Name, out var let))
            {
                if (let.Unit != unit || (let.Kind == GesSchemaTypeKind.Percentage) != percentage) throw Error(Code.UnitMismatch, value.Offset, $"Let '{value.Name}' has another kind or unit than its field.");
                return new GesResolvedValue { Value = let.Value, Offset = value.Offset };
            }

            if (!bound) throw MissingField(_holder, value.Name, Code.UnknownName, value.Offset, $"'{value.Name}' is no let of this schema; a step and a delta range never name a parameter.");
            if (!Parameters.TryGetValue(value.Name, out var parameter))
                throw _holder?.MayHave(value.Name) == true ? GesSchemaException.Hidden()
                    : Missing(GesMissing.Name, value.Name, Code.UnknownName, value.Offset, $"'{value.Name}' is neither a let of this schema nor a parameter of this file.");
            if (parameter.Unit != unit || (parameter.Kind == GesSchemaTypeKind.Percentage) != percentage) throw Error(Code.UnitMismatch, value.Offset, $"Parameter '{value.Name}' has another kind or unit than its field.");
            return new GesResolvedValue { Parameter = value.Name, Offset = value.Offset };
        }

        var literal = Constant(value);
        if (literal.Unit != unit || literal.IsPercent != percentage) throw Error(Code.UnitMismatch, value.Offset, "A value has another unit than its field.");
        return new GesResolvedValue { Value = literal.Value, Offset = value.Offset };
    }
}

/// <summary>The canonical form of a declaration and its hash.</summary>
internal static class GesSchemaCanonical
{
    internal const ulong FnvOffset = 14695981039346656037;
    internal const ulong FnvPrime = 1099511628211;

    internal static ulong Hash(string text)
    {
        var hash = FnvOffset;
        foreach (var value in Encoding.UTF8.GetBytes(text)) hash = (hash ^ value) * FnvPrime;
        return hash;
    }

    internal static string Hex(ulong hash) => hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Form(GesResolvedDeclaration root)
    {
        var parameters = new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer);
        var reach = new Reached([], parameters, []);
        Reach(root, reach);
        var builder = new StringBuilder("gess1\n");
        foreach (var parameter in parameters) WriteParameter(parameter, builder);
        foreach (var declaration in reach.Order!)
        {
            if (declaration is GesResolvedHandle handle) handle.WriteCanonical(builder);
            else Write((GesResolvedDeclaration)declaration, builder);
        }

        return builder.ToString();
    }

    private static void WriteParameter(KeyValuePair<string, GesSchemaTypeSyntax> parameter, StringBuilder builder)
        => builder.Append("parameter ").Append(parameter.Key).Append(' ').Append(ParameterKind(parameter.Value)).Append('\n');

    // The hash of what added fields bring to a declaration and everything it reaches, 0 without any. Its form is the header, then each
    // part in name order: the parameters, the added fields of each schema, and the schemas and handle types that only added fields reach
    // (specs/Schemas.md#extension-hash). `reached` holds the schemas the declaration reaches with them.
    internal static ulong ExtensionHash(GesResolvedDeclaration root, List<GesResolvedDeclaration> reached)
    {
        var extended = reached.FindAll(declaration => declaration.Added.Length > 0);
        if (extended.Count == 0) return 0;
        var plain = new Reached([], new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer), []);
        Reach(root, plain);
        var full = new Reached([], new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer), [], added: true);
        Reach(root, full);
        var builder = new StringBuilder("gess1 extend\n");
        foreach (var parameter in full.Parameters)
            if (!plain.Parameters.ContainsKey(parameter.Key)) WriteParameter(parameter, builder);
        extended.Sort((left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
        foreach (var declaration in extended)
        {
            builder.Append("extend ").Append(declaration.Name).Append('\n');
            var added = declaration.Added.ToArray();
            Array.Sort(added, (left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
            foreach (var field in added) WriteLine("field ", field, builder);
        }

        var schemas = new List<GesResolvedDeclaration>();
        var handles = new List<GesResolvedHandle>();
        foreach (var declaration in full.Order!)
        {
            if (plain.Seen.Contains(declaration)) continue;
            if (declaration is GesResolvedHandle handle) handles.Add(handle);
            else schemas.Add((GesResolvedDeclaration)declaration);
        }

        schemas.Sort((left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
        handles.Sort((left, right) => GesText.CompareScalarOrdinal(left.Name, right.Name));
        foreach (var declaration in schemas) Write(declaration, builder);
        foreach (var handle in handles) handle.WriteCanonical(builder);
        return Hash(builder.ToString());
    }

    // The form a handle hash runs over: the handle type's declaration and, for a type with a root, its root's. A handle type has
    // no parameters and never reaches its state.
    internal static string HandleForm(GesResolvedHandle handle)
    {
        var builder = new StringBuilder("gess1\n");
        handle.WriteCanonical(builder);
        handle.Root?.WriteCanonical(builder);
        return builder.ToString();
    }

    // An id, part or revision type: `Number` with its constraints, `Text max n` or the form of an id of several values.
    internal static void WriteHandleType(GesResolvedType type, StringBuilder builder)
    {
        if (type.IdForm is { } form) builder.Append(form.Canonical);
        else WriteType(type, builder);
    }

    // `set n type` for a List and `record { field ; field }` for a schema, without its name and without `untrimmed`, since an
    // id is never trimmed.
    internal static string IdForm(GesResolvedType type)
    {
        var builder = new StringBuilder();
        if (type.Reference is not { } record)
        {
            builder.Append("set ").Append(type.Max).Append(' ');
            WriteType(type.Element![0], builder, untrimmed: false);
            return builder.ToString();
        }

        builder.Append("record {");
        for (var index = 0; index < record.Fields.Length; index++) WriteField(index > 0 ? " ; " : " ", record.Fields[index], builder, untrimmed: false);
        return builder.Append(" }").ToString();
    }

    // The type of a network's party value, as a field writes it.
    internal static void WritePartyType(GesResolvedType type, StringBuilder builder) => WriteType(type, builder);

    internal static void Reach(GesResolvedDeclaration declaration, List<GesResolvedDeclaration> declarations, SortedDictionary<string, GesSchemaTypeSyntax> parameters)
        => Reach(declaration, new Reached(declarations, parameters, null, added: true));

    // The schemas, parameters and, for a canonical form, the declarations of schemas and handle types in reach order. A canonical form
    // reaches nothing through added fields; what a value may hold needs them.
    private sealed class Reached(List<GesResolvedDeclaration> declarations, SortedDictionary<string, GesSchemaTypeSyntax> parameters, List<object>? order, bool added = false)
    {
        internal bool Added { get; } = added;

        internal HashSet<object> Seen { get; } = [];

        internal List<GesResolvedDeclaration> Declarations { get; } = declarations;

        internal SortedDictionary<string, GesSchemaTypeSyntax> Parameters { get; } = parameters;

        internal List<object>? Order { get; } = order;
    }

    private static void Reach(GesResolvedDeclaration declaration, Reached reach)
    {
        if (!reach.Seen.Add(declaration)) return;
        reach.Declarations.Add(declaration);
        reach.Order?.Add(declaration);
        foreach (var field in reach.Added ? declaration.Fields : declaration.Declared)
            foreach (var type in field.Alternatives) Reach(type, field.Scope, reach);
        foreach (var member in declaration.Members) Reach(member, reach);
    }

    // A handle type is written where it is first reached, followed by its root; its state is not reached.
    private static void Reach(GesResolvedHandle handle, Reached reach)
    {
        if (reach.Order is null || !reach.Seen.Add(handle)) return;
        reach.Order.Add(handle);
        if (handle.Root is { } root) Reach(root, reach);
    }

    private static void Reach(GesResolvedType type, GesFileScope scope, Reached reach)
    {
        ReachValues(type.Constraints, scope, reach.Parameters);
        if (type.Axes is { } axes)
            foreach (var axis in axes) ReachValues(axis.Constraints, scope, reach.Parameters);
        if (type.Handle is { } handle) Reach(handle, reach);
        if (type.Element is { } element)
            foreach (var alternative in element) Reach(alternative, scope, reach);
        if (type.Reference is { } reference) Reach(reference, reach);
    }

    private static void ReachValues(GesResolvedConstraints constraints, GesFileScope scope, SortedDictionary<string, GesSchemaTypeSyntax> parameters)
    {
        foreach (var value in new[] { constraints.Lower, constraints.Upper })
            if (value is { IsParameter: true })
            {
                var declared = scope.Parameters[value.Parameter];
                if (parameters.TryGetValue(value.Parameter, out var other) && (other.Kind != declared.Kind || other.Unit != declared.Unit))
                    throw scope.Error(Code.DuplicateName, value.Offset, $"Parameter '{value.Parameter}' has another kind or unit in another file.");
                parameters[value.Parameter] = declared;
            }
    }

    internal static string ParameterKind(GesSchemaTypeSyntax type) => type.Kind switch
    {
        GesSchemaTypeKind.Percentage => "Percentage",
        GesSchemaTypeKind.Quantity => $"Quantity({type.Unit.ToTypeName()})",
        _ => "Number"
    };

    internal static string LetKind(GesResolvedLet let) => let.Kind switch
    {
        GesSchemaTypeKind.Percentage => "Percentage",
        GesSchemaTypeKind.Quantity => $"Quantity({let.Unit.ToTypeName()})",
        _ => "Number"
    };

    private static void Write(GesResolvedDeclaration declaration, StringBuilder builder)
    {
        switch (declaration.Kind)
        {
            case GesSchemaKind.Schema:
                builder.Append("schema ").Append(declaration.Name);
                if (declaration.Packed) builder.Append(" packed ").Append(declaration.PackedWidth);
                builder.Append('\n');
                foreach (var let in declaration.Lets) builder.Append("let ").Append(let.Name).Append(' ').Append(LetKind(let)).Append(' ').Append(let.Value.Canonical).Append('\n');
                foreach (var field in declaration.Declared) WriteLine("field ", field, builder);
                foreach (var computed in declaration.Computed) WriteComputed(computed, builder);
                WriteFilters(declaration, builder);
                break;
            case GesSchemaKind.Message:
                builder.Append("message ").Append(declaration.Name);
                if (declaration.Tags.Length > 0)
                {
                    builder.Append(" tags");
                    foreach (var tag in declaration.Tags) builder.Append(" #").Append(tag);
                }

                builder.Append('\n');
                foreach (var field in declaration.Fields) WriteLine("argument ", field, builder);
                break;
            default:
                builder.Append("messages ").Append(declaration.Name).Append('\n');
                foreach (var field in declaration.Fields) WriteLine("argument ", field, builder);
                foreach (var member in declaration.Members) builder.Append("member ").Append(member.Name).Append('\n');
                break;
        }
    }

    // The rules a filtered projection's entries pass, innermost first. Each `where` line is followed by the fields of its
    // source that the rule reads, directly or through computed fields, in the source's order, so the hash covers them too.
    private static void WriteFilters(GesResolvedDeclaration declaration, StringBuilder builder)
    {
        if (declaration.Source is not { } source) return;
        WriteFilters(source, builder);
        if (declaration.Filter is not { } filter) return;
        builder.Append("where ");
        GesComputedCanonical.Write(filter.Expression, builder);
        builder.Append('\n');
        var read = new HashSet<string>(StringComparer.Ordinal);
        CollectReads(filter.Expression, source, read);
        foreach (var field in source.Declared)
        {
            if (read.Contains(field.Name)) WriteLine("reads field ", field, builder);
        }

        foreach (var computed in source.Computed)
        {
            if (!read.Contains(computed.Name)) continue;
            builder.Append("reads ");
            WriteComputed(computed, builder);
        }
    }

    // The source fields a rule names, and those the computed fields it names read in turn.
    private static void CollectReads(GesComputedNode node, GesResolvedDeclaration source, HashSet<string> read)
    {
        if (node.Op == GesComputedOp.Field && read.Add(node.Path[0]))
        {
            foreach (var computed in source.Computed)
            {
                if (computed.Name == node.Path[0]) CollectReads(computed.Expression, source, read);
            }
        }

        foreach (var child in node.Children) CollectReads(child, source, read);
    }

    private static void WriteComputed(GesResolvedComputed computed, StringBuilder builder)
    {
        builder.Append("computed ").Append(computed.Name).Append(' ').Append(computed.Kind switch
        {
            GesSchemaTypeKind.Quantity => "Quantity(" + computed.Unit.ToTypeName() + ")",
            _ when computed.IsSpatial && computed.Unit != GesQuantityUnit.UnitNone => computed.Kind + "(" + computed.Unit.ToTypeName() + ")",
            _ => computed.Kind.ToString()
        });
        if (computed.Integer) builder.Append(" integer");
        if (computed.Optional) builder.Append(" optional");
        builder.Append(' ');
        GesComputedCanonical.Write(computed.Expression, builder);
        builder.Append('\n');
    }

    private static void WriteLine(string prefix, GesResolvedField field, StringBuilder builder)
    {
        WriteField(prefix, field, builder);
        builder.Append('\n');
    }

    private static void WriteField(string prefix, GesResolvedField field, StringBuilder builder, bool untrimmed = true)
    {
        builder.Append(prefix);
        if (field.Unlabeled) builder.Append("_ ");
        builder.Append(field.Name).Append(' ');
        WriteUnion(field.Alternatives, builder, untrimmed);
        if (field.Marker == GesSchemaFieldMarker.Optional) builder.Append(" optional");
        else if (field.Marker == GesSchemaFieldMarker.Key) builder.Append(" key");
        if (field.Default is { } fallback)
        {
            builder.Append(" default ");
            builder.Append(fallback.Kind switch
            {
                GesSchemaDefaultKind.Number => fallback.Value.Canonical,
                GesSchemaDefaultKind.Boolean => fallback.Boolean ? "true" : "false",
                GesSchemaDefaultKind.Tag => "#" + fallback.Name,
                GesSchemaDefaultKind.Text => Quoted(fallback.Name),
                GesSchemaDefaultKind.Record => RecordText(fallback),
                GesSchemaDefaultKind.Empty => field.Alternatives[0].Kind == GesSchemaTypeKind.Map ? "[:]" : "[]",
                _ => "field " + fallback.Name
            });
        }
    }

    // `[:]`, or `[name: value, ...]` in the field order of the record's schema.
    private static string RecordText(GesResolvedDefault fallback)
    {
        if (fallback.Entries.Length == 0) return "[:]";
        var builder = new StringBuilder("[");
        for (var index = 0; index < fallback.Entries.Length; index++)
        {
            var entry = fallback.Entries[index];
            if (index > 0) builder.Append(", ");
            builder.Append(entry.Field.Name).Append(": ").Append(entry.Value.Kind switch
            {
                GesSchemaDefaultKind.Number => entry.Value.Value.Canonical,
                GesSchemaDefaultKind.Boolean => entry.Value.Boolean ? "true" : "false",
                GesSchemaDefaultKind.Tag => "#" + entry.Value.Name,
                GesSchemaDefaultKind.Text => Quoted(entry.Value.Name),
                _ => RecordText(entry.Value)
            });
        }

        return builder.Append(']').ToString();
    }

    // A text in double quotes with each `"` doubled, as a GES text literal.
    private static string Quoted(string text)
    {
        var builder = new StringBuilder();
        GesTextLiteralReader.AppendQuoted(builder, text);
        return builder.ToString();
    }

    // The canonical type of a field that a sibling may default to, without delta ranges and `untrimmed`, which constrain no value, and with
    // the tag set a Tag takes its members from, since generated code names the type after it. Null for a union, Flags, a
    // closed Tag written in place and a List of one of them: generated code gives each such field a type of its own.
    internal static string? DefaultType(GesResolvedType[] alternatives)
    {
        var builder = new StringBuilder();
        return DefaultType(alternatives, builder) ? builder.ToString() : null;
    }

    private static bool DefaultType(GesResolvedType[] alternatives, StringBuilder builder)
    {
        if (alternatives.Length != 1) return false;
        var type = alternatives[0];
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Flags:
            case GesSchemaTypeKind.Tag when type.Tags is not null && type.TagSet.Length == 0:
                return false;
            case GesSchemaTypeKind.Tag when type.TagSet.Length > 0:
                builder.Append(':').Append(type.TagSet);
                return true;
            case GesSchemaTypeKind.List when type.Element is { } element:
                builder.Append("List(");
                if (!DefaultType(element, builder)) return false;
                builder.Append(')');
                if (type.Max is { } max) builder.Append(type.Exact ? " exactly " : " max ").Append(max);
                if (type.Depth > 0) builder.Append(" depth ").Append(type.Depth);
                return true;
            case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity or GesSchemaTypeKind.Dice:
                WriteType(new GesResolvedType { Kind = type.Kind, Unit = type.Unit, Max = type.Max, Constraints = WithoutDelta(type.Constraints) }, builder);
                return true;
            case GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc:
                var axes = type.Axes is { } written ? Array.ConvertAll(written, axis => new GesResolvedAxis { Axis = axis.Axis, Constraints = WithoutDelta(axis.Constraints) }) : null;
                WriteType(new GesResolvedType { Kind = type.Kind, Unit = type.Unit, Max = type.Max, Axes = axes }, builder);
                return true;
            default:
                WriteType(type, builder, untrimmed: false);
                return true;
        }
    }

    private static GesResolvedConstraints WithoutDelta(GesResolvedConstraints constraints)
        => new() { Integer = constraints.Integer, Wrapping = constraints.Wrapping, Lower = constraints.Lower, Upper = constraints.Upper, Step = constraints.Step };

    private static void WriteUnion(GesResolvedType[] alternatives, StringBuilder builder, bool untrimmed = true)
    {
        for (var index = 0; index < alternatives.Length; index++)
        {
            if (index > 0) builder.Append(" | ");
            WriteType(alternatives[index], builder, untrimmed);
        }
    }

    // The type with its clauses; `untrimmed` is left out only where two types are compared as defaults.
    private static void WriteType(GesResolvedType type, StringBuilder builder, bool untrimmed = true)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Quantity:
                builder.Append("Quantity(").Append(type.Unit.ToTypeName()).Append(')');
                WriteConstraints(type.Constraints, builder);
                break;
            case GesSchemaTypeKind.Number:
                builder.Append("Number");
                WriteConstraints(type.Constraints, builder);
                break;
            case GesSchemaTypeKind.Percentage:
                builder.Append("Percentage");
                WriteConstraints(type.Constraints, builder);
                break;
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
            case GesSchemaTypeKind.Box:
            case GesSchemaTypeKind.Poly:
            case GesSchemaTypeKind.Disc:
                builder.Append(type.Kind.ToString()).Append('(');
                builder.Append(type.Unit == GesQuantityUnit.UnitNone ? "none" : type.Unit.ToTypeName()).Append(')');
                if (type.Max is { } polyMax) builder.Append(" max ").Append(polyMax);
                if (type.Axes is { } axes)
                {
                    builder.Append(" {");
                    for (var index = 0; index < axes.Length; index++)
                    {
                        if (index > 0) builder.Append(" ;");
                        builder.Append(' ').Append(axes[index].Axis);
                        WriteConstraints(axes[index].Constraints, builder);
                    }

                    builder.Append(" }");
                }

                break;
            case GesSchemaTypeKind.Tag:
                builder.Append("Tag");
                if (type.Tags is { } tags)
                {
                    builder.Append('(');
                    for (var index = 0; index < tags.Length; index++)
                    {
                        if (index > 0) builder.Append(' ');
                        builder.Append('#').Append(tags[index]);
                    }

                    builder.Append(')');
                }

                if (type.Max is { } tagMax) builder.Append(" max ").Append(tagMax);
                WriteAnchor(type, builder);
                break;
            case GesSchemaTypeKind.Failure:
                builder.Append("Failure");
                if (type.Tags is { } reasons)
                {
                    builder.Append('(');
                    for (var index = 0; index < reasons.Length; index++)
                    {
                        if (index > 0) builder.Append(' ');
                        builder.Append('#').Append(reasons[index]);
                    }

                    builder.Append(')');
                }

                if (type.Reference is { } details) builder.Append(" with ").Append(details.Name);
                break;
            case GesSchemaTypeKind.Flags:
                builder.Append("Flags(");
                for (var index = 0; index < type.Tags!.Length; index++)
                {
                    if (index > 0) builder.Append(' ');
                    builder.Append('#').Append(type.Tags[index]);
                }

                builder.Append(')');
                break;
            case GesSchemaTypeKind.Text:
                builder.Append("Text");
                if (type.Max is { } textMax) builder.Append(" max ").Append(textMax);
                if (type.Untrimmed && untrimmed) builder.Append(" untrimmed");
                WriteAnchor(type, builder);
                break;
            case GesSchemaTypeKind.Bytes:
                builder.Append("Bytes");
                if (type.Max is { } bytesMax) builder.Append(" max ").Append(bytesMax);
                break;
            case GesSchemaTypeKind.Dice:
                builder.Append("Dice");
                if (type.Max is { } diceMax) builder.Append(" max ").Append(diceMax);
                WriteConstraints(type.Constraints, builder);
                break;
            case GesSchemaTypeKind.List:
                builder.Append("List");
                if (type.Element is { } element)
                {
                    builder.Append('(');
                    WriteUnion(element, builder, untrimmed);
                    builder.Append(')');
                }

                if (type.Max is { } listMax) builder.Append(type.Exact ? " exactly " : " max ").Append(listMax);
                if (type.Depth > 0) builder.Append(" depth ").Append(type.Depth);
                WriteAnchor(type, builder);
                break;
            case GesSchemaTypeKind.Handler:
                builder.Append("Handler");
                WriteAnchor(type, builder);
                break;
            case GesSchemaTypeKind.Type:
                builder.Append("Type");
                if (type.BoundHandle is { } boundHandle) builder.Append(" of @").Append(boundHandle.Name);
                else if (type.BoundSchema is { } boundSchema) builder.Append(" of ").Append(boundSchema.Name);
                else if (type.BoundNamed.Length > 0) builder.Append(" of ").Append(type.BoundNamed);
                else if (type.Bound != GesSchemaTypeBound.Any) builder.Append(type.Bound switch { GesSchemaTypeBound.Handle => " handle", GesSchemaTypeBound.Schema => " schema", _ => " named" });
                break;
            case GesSchemaTypeKind.Dependent:
                builder.Append(type.Anchor == GesSchemaAnchorKind.TypeAt ? "type at " : "value of ").Append(type.AnchorName);
                break;
            case GesSchemaTypeKind.Reference:
                builder.Append(type.ReferenceName);
                break;
            case GesSchemaTypeKind.Handle:
                builder.Append('@').Append(type.Handle!.Name);
                if (type.Projection is { } projected) builder.Append('(').Append(projected.Name).Append(')');
                if (type.Versioned) builder.Append('~');
                if (type.Within is { } within) builder.Append(" in ").Append(within.Name);
                WriteWhen(type, builder);
                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                builder.Append(type.Kind.ToString());
                if (type.DurationForm != GesSchemaDurationForm.Full) builder.Append(type.DurationForm == GesSchemaDurationForm.Exact ? " exact" : " calendar");
                if (type.Constraints.Lower is { } lower)
                    builder.Append(" between ").Append(Quoted(GesSchemaTemporal.Write(type.Kind, GesSchemaTemporal.Count(lower.Value)))).Append(' ').Append(Quoted(GesSchemaTemporal.Write(type.Kind, GesSchemaTemporal.Count(type.Constraints.Upper!.Value))));
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } key:
                builder.Append("Map(@").Append(key.Name).Append(" -> ");
                WriteUnion(type.Element!, builder, untrimmed);
                builder.Append(')');
                if (type.Max is { } mapMax) builder.Append(" max ").Append(mapMax);
                break;
            default:
                builder.Append(type.Kind.ToString());
                break;
        }
    }

    // The anchor after a Text, Tag, Handler or List, as written (specs/Schemas.md#canonical-form).
    private static void WriteAnchor(GesResolvedType type, StringBuilder builder)
    {
        switch (type.Anchor)
        {
            case GesSchemaAnchorKind.Path:
                builder.Append(" path in ").Append(type.AnchorName);
                if (type.Roots.Length > 0) builder.Append(" with roots ").Append(string.Join(" ", type.Roots));
                if (type.Relative) builder.Append(" relative");
                if (type.RelativeTo.Length > 0) builder.Append(" to ").Append(type.RelativeTo);
                if (type.Enclosing.Length > 0) builder.Append(" to enclosing ").Append(type.Enclosing);
                if (type.EnclosingTag.Length > 0)
                {
                    builder.Append(" or ").Append(type.EnclosingTag).Append(" (");
                    for (var index = 0; index < type.TagStarts.Length; index++)
                    {
                        if (index > 0) builder.Append(' ');
                        builder.Append('#').Append(type.TagStarts[index].Tag).Append(' ');
                        WriteType(type.TagStarts[index].Type, builder);
                    }

                    builder.Append(')');
                }

                break;
            case GesSchemaAnchorKind.Name: builder.Append(" name in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Argument: builder.Append(" argument of ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Handler: builder.Append(" in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Covering: builder.Append(" covering ").Append(type.AnchorName); break;
        }

        if (type.EntryList is { } list)
        {
            builder.Append('.').Append(list.List);
            list.WriteBy(builder, type.OrFirst, " ", " ");
        }
        else if (type.OrFirst) builder.Append(" or first");

        WriteWhen(type, builder);
    }

    private static void WriteWhen(GesResolvedType type, StringBuilder builder)
    {
        if (type.When.Length > 0)
            builder.Append(" when ").Append(type.When).Append(" (").Append(string.Join(" ", Array.ConvertAll(type.WhenTags, tag => "#" + tag.Tag))).Append(')');
    }

    private static void WriteConstraints(GesResolvedConstraints constraints, StringBuilder builder)
    {
        if (constraints.Integer) builder.Append(" integer");
        if (constraints.Lower is { } lower)
        {
            builder.Append(constraints.Wrapping ? " wrapping between " : " between ");
            builder.Append(Value(lower)).Append(' ').Append(Value(constraints.Upper!));
        }

        if (constraints.Step is { } step) builder.Append(" step ").Append(Value(step));
        if (constraints.Delta is { } delta) builder.Append(" delta ").Append(Value(delta));
    }

    private static string Value(GesResolvedValue value) => value.IsParameter ? value.Parameter : value.Value.Canonical;
}
