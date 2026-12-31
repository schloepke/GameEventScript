// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using GameEventScript.Compiler;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesDiagnosticCodes;
using static GameEventScript.Api.GesDiagnosticSymbolKind;
using static GameEventScript.Compiler.GesCallableKind;

namespace GameEventScript.Api;

/// <summary>
/// Compiles source text into immutable Programs using the optional GameEventScript.Compiler package.
/// </summary>
public sealed class GesProgramBuilder
{
    private readonly List<SourceInput> _sources = [];
    private GesCompileOptions _options = new();
    private IGesExternalTypeCatalog _externalTypeCatalog = GesEmptyExternalTypeCatalog.Instance;
    private HashSet<string>? _enumerableHandleTypes;
    private readonly Dictionary<string, GesHandleAccess> _handleAccess = new(StringComparer.Ordinal);
    private GesSchemaSet? _schemas;
    private string[]? _open;
    private readonly List<string> _imports = [];
    private GesImports _imported = GesImports.Empty;
    private IReadOnlyList<GesDiagnostic> _warnings = [];

    /// <summary>
    /// Creates an empty source builder with default compile options.
    /// </summary>
    /// <remarks>C# 14 consumers can also use <c>GameEventScriptProgram.CreateBuilder()</c>.</remarks>
    public GesProgramBuilder()
    {
    }

    /// <summary>
    /// Selects the portable debug metadata generated for bytecode dumps and tooling.
    /// </summary>
    /// <param name="options">The independently selectable debug sections. Defaults to all debug sections.</param>
    /// <returns>The current instance of <see cref="GesProgramBuilder"/> with the specified debug setting applied.</returns>
    public GesProgramBuilder WithDebugInfo(GesDebugInfoOptions options = GesDebugInfoOptions.All)
    {
        _options = new GesCompileOptions
        {
            DebugInfo = options,
            ProgramVersion = _options.ProgramVersion
        };
        return this;
    }

    /// <summary>Sets the stable application-defined program version stored in binary metadata.</summary>
    /// <param name="version">The version, or zero for development/unspecified programs.</param>
    /// <returns>The current builder instance.</returns>
    public GesProgramBuilder WithProgramVersion(ulong version)
    {
        _options = new GesCompileOptions
        {
            DebugInfo = _options.DebugInfo,
            ProgramVersion = version
        };
        return this;
    }

    /// <summary>
    /// Configures the declarative external GameEventScript types that may be referenced by compiled scripts. Imports bring external types
    /// as well, those that schemas declare and those of <c>ges.geometry</c> and <c>ges.host</c>; the same type from both is a
    /// <see cref="GesDiagnosticCodes.ValidateDuplicateType"/> error at the import.
    /// </summary>
    /// <param name="catalog">The portable external type catalog to use during compilation.</param>
    /// <returns>The current builder instance.</returns>
    public GesProgramBuilder WithExternalTypeCatalog(IGesExternalTypeCatalog catalog)
    {
        _externalTypeCatalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        return this;
    }

    /// <summary>
    /// Gives the compiler the schemas that imports name, those written in the sources and those of <see cref="WithImports"/>
    /// (specs/Language.md#imports). A compilation has one set; a later call replaces it and its open list. The set alone brings
    /// nothing into the sources. The modules <c>ges.geometry</c> and <c>ges.host</c> need no set. Neither a host nor an extension registry is needed to compile with it.
    /// </summary>
    /// <param name="schemas">The schema set.</param>
    /// <param name="open">What the sources may import themselves, each entry spelled as an import without the word <c>import</c>, such as
    /// <c>engine.damage</c>, <c>@Target</c> or <c>inbound DamageEvents leading (drone)</c>. An entry opens exactly what the same import
    /// brings. <see langword="null"/> opens everything, the modules that GES ships included, an empty list nothing. An entry with an error is reported by <see cref="Compile"/> at source
    /// <c>open</c>, its line being the place in the list.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/> or an element of <paramref name="open"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An element of <paramref name="open"/> contains an unpaired surrogate.</exception>
    public GesProgramBuilder WithSchemas(GesSchemaSet schemas, IEnumerable<string>? open = null)
    {
        _ = schemas ?? throw new ArgumentNullException(nameof(schemas));
        string[]? entries = open is null ? null : [.. open];
        foreach (var entry in entries ?? []) GesText.RequireValidUnicode(entry ?? throw new ArgumentNullException(nameof(open)), nameof(open));
        _schemas = schemas;
        _open = entries;
        return this;
    }

    /// <summary>
    /// Adds standard imports, which count as if every source had written them (specs/Language.md#imports). Each is spelled as an import without
    /// the word <c>import</c>: <c>engine.damage</c>, <c>:SensorContact, @Target from engine.perception</c> or
    /// <c>inbound DamageEvents leading (drone)</c>. They are not bound by the open list of <see cref="WithSchemas"/>. An error in one is reported by
    /// <see cref="Compile"/> at source <c>imports</c>, its line being the place among all standard imports.
    /// </summary>
    /// <param name="imports">The imports, added to those of earlier calls.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="imports"/> or one of its elements is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An element contains an unpaired surrogate.</exception>
    public GesProgramBuilder WithImports(params string[] imports)
    {
        foreach (var import in imports ?? throw new ArgumentNullException(nameof(imports))) GesText.RequireValidUnicode(import ?? throw new ArgumentNullException(nameof(imports)), nameof(imports));
        _imports.AddRange(imports);
        return this;
    }

    // The messages a host without schemas delivers and takes, such as those of `ges run`; the warnings of imports know them, but they
    // turn no check on. Those it takes are known by name, with any arguments.
    internal GesProgramBuilder WithHostMessages(IReadOnlyList<GesMessageSignature> received, IReadOnlyList<string> taken)
    {
        HostReceived = received;
        HostTaken = taken;
        return this;
    }

    internal IReadOnlyList<GesMessageSignature> HostReceived { get; private set; } = [];

    internal IReadOnlyList<string> HostTaken { get; private set; } = [];

    /// <summary>
    /// What the imports of the last <see cref="Compile"/> call brought, the standard ones and those of all sources together; empty before the
    /// first call. After a failed compilation it holds what the valid imports bring, which an editor can offer while a source has errors.
    /// </summary>
    public GesImports Imported => _imported;

    /// <summary>
    /// Tells the compiler what the sources may do with the stores of external handle types (specs/Language.md#ownership): a transaction
    /// block that writes a type marked <see cref="GesHandleAccess.ReadOnly"/> or <see cref="GesHandleAccess.Cached"/> is a
    /// <see cref="GesDiagnosticCodes.ValidateInvalidVerb"/> error, while a block on any other type compiles and the host decides when it
    /// runs. A mark applies to the named type, not to its roots, whether <see cref="WithImports"/> or a source imports it. The mark of a
    /// type that the compilation does not import has no effect. A later call replaces the marks of the names it gives and keeps all others.
    /// </summary>
    /// <param name="access">What the sources may do with the stores of these types.</param>
    /// <param name="names">The handle type names without <c>@</c>.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="names"/> or one of its elements is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="access"/> is no defined value.</exception>
    public GesProgramBuilder WithHandleAccess(GesHandleAccess access, params string[] names)
    {
        if (access is < GesHandleAccess.Unknown or > GesHandleAccess.Cached) throw new ArgumentOutOfRangeException(nameof(access));
        foreach (var name in names ?? throw new ArgumentNullException(nameof(names))) _ = name ?? throw new ArgumentNullException(nameof(names));
        foreach (var name in names) _handleAccess[name] = access;
        return this;
    }

    /// <summary>
    /// Tells the compiler which handle types the host enumerates (<see cref="IGesHandleResolver.Handles(GesHandle?)"/>), so that a
    /// store read of any other declared type, which reads as Nothing, reports a
    /// <see cref="GesDiagnosticCodes.ValidateHandleTypeNotEnumerable"/> warning in <see cref="Warnings"/>. Without this
    /// call the compiler does not know and warns about none; each call replaces the previous set.
    /// </summary>
    /// <param name="names">The handle type names without <c>@</c>.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="names"/> or one of its elements is <see langword="null"/>.</exception>
    public GesProgramBuilder WithEnumerableHandleTypes(IEnumerable<string> names)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names ?? throw new ArgumentNullException(nameof(names))) set.Add(name ?? throw new ArgumentNullException(nameof(names)));
        _enumerableHandleTypes = set;
        return this;
    }

    /// <summary>
    /// The warnings of the last <see cref="Compile"/> call, in report order; empty before the first call. Warnings do
    /// not fail a compilation, and a failed compilation reports them as of its validation.
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Warnings => _warnings;

    /// <summary>
    /// Adds a GameEventScript source string to the builder.
    /// </summary>
    /// <param name="text">The content of the script to be added.</param>
    /// <param name="sourceName">
    /// An optional string representing the source name of the script (e.g., file name).
    /// </param>
    /// <returns>
    /// The current instance of <see cref="GesProgramBuilder"/> to allow method chaining.
    /// </returns>
    public GesProgramBuilder AddScript(string text, string? sourceName = null)
    {
        var source = GesText.PrepareSource(text ?? throw new ArgumentNullException(nameof(text)), nameof(text));
        _sources.Add(new SourceInput(source, sourceName));
        return this;
    }

    /// <summary>
    /// Compiles the configured GameEventScript sources into GameEventScript bytecode.
    /// </summary>
    /// <param name="options">Optional compilation options that specify settings for bytecode generation.</param>
    /// <returns>The generated GameEventScript bytecode.</returns>
    /// <exception cref="GesCompileException">
    /// Thrown for invalid source, including a <see cref="GesDiagnosticCodes.ParseSourceNestingExceeded"/>
    /// diagnostic when the portable source nesting limits are exceeded.
    /// </exception>
    public GameEventScriptProgram Compile(GesCompileOptions? options = null)
    {
        var compileOptions = options ?? _options;
        return GesCompiler.Compile(BuildModule(compileOptions), compileOptions);
    }

    /// <summary>
    /// Builds and returns a new internal module model based on the configured sources.
    /// </summary>
    /// <returns>A built <see cref="GesSyntaxTreeModule"/> instance.</returns>
    /// <exception cref="GesCompileException">
    /// Thrown when errors are encountered during the build process.
    /// </exception>
    internal GesSyntaxTreeModule BuildModule(GesCompileOptions? options = null)
    {
        var compileOptions = options ?? _options;
        _warnings = [];
        _imported = GesImports.Empty;
        var trees = new GesSyntaxTree[_sources.Count];
        var modules = new GesParsedScript[_sources.Count];
        // The lists of the host come before every source; then each source's own rules report, in source order, and the
        // program-wide rules follow.
        var syntaxErrors = new List<GesDiagnostic>();
        var open = _open is null ? null : ReadImports(_open, GesImportResolver.OpenSource, syntaxErrors);
        var standardImports = ReadImports(_imports, GesImportResolver.ImportsSource, syntaxErrors);
        var sourceImports = new (string SourceName, string ModuleName, IReadOnlyList<GesImportSyntax> Imports)[_sources.Count];
        var sourceDiagnostics = new List<GesDiagnostic>();
        for (var index = 0; index < _sources.Count; index++)
        {
            var source = _sources[index];
            var imports = new List<GesImportSyntax>();
            var tree = GesSyntaxBinder.Parse(source.Text, source.SourceName, checked((uint)index), syntaxErrors, sourceDiagnostics, imports, out var moduleName);
            if (tree is not null) trees[index] = tree;
            sourceImports[index] = (string.IsNullOrWhiteSpace(source.SourceName) ? "UnknownSource" : source.SourceName!, moduleName, imports);
        }

        // With a syntax error the rest of the program is unknown. Only the imports are checked beside it, since the schemas alone decide them.
        if (syntaxErrors.Count > 0)
        {
            var parseErrors = new GesValidationErrors();
            parseErrors.AddRange(syntaxErrors);
            _imported = GesImportResolver.Resolve(_schemas, open, standardImports, sourceImports, parseErrors, (open?.Count < _open?.Length, standardImports.Count < _imports.Count)).Describe();
            parseErrors.ThrowIfAny();
        }

        // The warnings of imports read what the binder notes; without an import it notes nothing.
        var hasImports = standardImports.Count > 0 || Array.Exists(sourceImports, static source => source.Imports.Count > 0);
        var notes = hasImports ? new GesExchangeNotes[_sources.Count] : null;
        for (var index = 0; index < _sources.Count; index++)
        {
            if (notes is not null) notes[index] = new GesExchangeNotes();
            modules[index] = GesSyntaxBinder.Bind(trees[index], _sources[index].SourceName, checked((uint)index), notes?[index]);
        }

        var errors = new GesValidationErrors();
        errors.AddRange(sourceDiagnostics);
        var resolved = GesImportResolver.Resolve(_schemas, open, standardImports, sourceImports, errors);
        _imported = resolved.Describe();
        var importedHandleTypes = resolved.HandleTypes();
        var importedSchemas = resolved.Schemas();
        var externalTypeNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in _externalTypeCatalog.Types) externalTypeNames.Add(type.Name);
        foreach (var (external, _, _) in resolved.Externals()) externalTypeNames.Add(external.Syntax.Name);
        var constants = BuildConstantDefinitionMap(modules, errors);
        var typeDefinitions = BuildTypeDefinitionMap(modules, errors);
        var validationTypeDefinitions = BuildValidationTypeDefinitionMap(typeDefinitions, _externalTypeCatalog, importedHandleTypes, importedSchemas, resolved, modules, errors, out var schemaTypeNames);
        var predicateDefinitions = BuildPredicateDefinitionMap(modules, errors);
        var functionDefinitions = BuildFunctionDefinitionMap(modules, errors);
        var callables = BuildCallableDefinitionMap(predicateDefinitions, functionDefinitions);
        var handlers = BuildHandlerMap(modules);

        var predicateNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in predicateDefinitions.Values) predicateNames.Add(definition.Name);
        var reportedConflictNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in functionDefinitions.Values)
        {
            var conflictName = definition.Name;
            if (!predicateNames.Contains(conflictName) || !reportedConflictNames.Add(conflictName))
            {
                continue;
            }

            var conflictModule = FindModuleWithCallable(modules, conflictName, true) ??
                                 FindModuleWithCallable(modules, conflictName, false);
            var conflictNode = FindCallableNode(conflictModule?.FunctionDefinitions, conflictName) ??
                               (GesScriptNode?)FindCallableNode(conflictModule?.PredicateDefinitions, conflictName);
            errors.Add(conflictModule, $"Name '{conflictName}' is declared as both a predicate and a function", conflictName, GlobalDefinition, ValidatePredicateFunctionConflict, conflictNode);
        }

        var handleTypes = BuildHandleTypeMap(importedHandleTypes, modules, typeDefinitions, validationTypeDefinitions, schemaTypeNames, errors);
        GesAstValidator.ValidateModules(modules, callables, validationTypeDefinitions, constants, handleTypes, _enumerableHandleTypes, _handleAccess, resolved.HasHostLibrary || GesHostLibrary.IsOffered(_externalTypeCatalog), resolved, schemaTypeNames, typeDefinitions, errors);
        _warnings = errors.Warnings.Count == 0 ? [] : [.. errors.Warnings];

        errors.ThrowIfAny();

        var sourceDocuments = new GesSourceDocument[_sources.Count];
        for (var index = 0; index < _sources.Count; index++)
        {
            var source = _sources[index];
            sourceDocuments[index] = new GesSourceDocument(checked((uint)index), string.IsNullOrEmpty(source.SourceName) ? "UnknownSource" : source.SourceName!, source.Text);
        }
        var moduleResult = new GesSyntaxTreeModule(ResolveModuleName(modules, errors), constants, typeDefinitions, callables, handlers, externalTypeNames, sourceDocuments, handleTypes, modules.Length > 0 ? modules[0].SourceRange : null)
        {
            ImportedSchemas = importedSchemas
        };
        errors.ThrowIfAny();
        if (notes is not null)
        {
            GesImportCheck.Warn(resolved, _externalTypeCatalog, HostReceived, HostTaken, modules, notes, errors);
            if (errors.Warnings.Count > _warnings.Count) _warnings = [.. errors.Warnings];
        }

        return GesAstOptimizer.Optimize(moduleResult);
    }

    // Reads the texts of a list of the host; those with a syntax error are reported and left out.
    private static List<GesImportResolver.HostImport> ReadImports(IReadOnlyList<string> texts, string sourceName, List<GesDiagnostic> errors)
    {
        var result = new List<GesImportResolver.HostImport>(texts.Count);
        for (var index = 0; index < texts.Count; index++)
        {
            if (GesImportSyntax.Parse(texts[index], out var error) is { } import) result.Add(new GesImportResolver.HostImport(import, index + 1));
            else errors.Add(GesSyntaxBinder.Convert(error! with { Line = index + 1, EndLine = index + 1 }, GesDiagnosticPhase.Parse, sourceName, null));
        }

        return result;
    }

    private sealed record SourceInput(string Text, string? SourceName);

    private static string ResolveModuleName(IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors)
    {
        var result = string.Empty;
        for (var index = 0; index < modules.Count; index++)
        {
            var candidate = modules[index].ModuleName;
            if (string.IsNullOrEmpty(candidate)) continue;
            if (string.IsNullOrEmpty(result))
            {
                result = candidate;
                continue;
            }

            if (!string.Equals(result, candidate, StringComparison.Ordinal))
            {
                errors.Add(modules[index], $"Module '{candidate}' does not match module '{result}' declared by another source", candidate, GlobalDefinition, ValidateInvalidIdentifierCase);
            }
        }

        return result;
    }

    private static Dictionary<string, GesExpressionNode> BuildConstantDefinitionMap(IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors)
    {
        var map = new Dictionary<string, GesExpressionNode>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var definition in module.ConstantDefinitions)
            {
                if (!map.TryAdd(definition.Name, definition.Value))
                {
                    errors.Add(module, $"Constant '${definition.Name}' is defined more than once", definition.Name, GlobalDefinition, ValidateDuplicateConstant, definition);
                }
            }
        }

        return map;
    }

    private static GesParsedScript? FindModuleWithCallable(IReadOnlyList<GesParsedScript> modules, string name, bool function)
    {
        for (var moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
        {
            var module = modules[moduleIndex];
            var definitions = function
                ? (IReadOnlyList<GesScriptNode>)module.FunctionDefinitions
                : module.PredicateDefinitions;
            if (FindCallableNode(definitions, name) is not null)
            {
                return module;
            }
        }

        return null;
    }

    private static GesScriptNode? FindCallableNode(IReadOnlyList<GesScriptNode>? definitions, string name)
    {
        if (definitions is null)
        {
            return null;
        }

        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            var definitionName = definition switch
            {
                GesFunctionDefinitionNode function => function.Name,
                GesPredicateDefinitionNode predicate => predicate.Name,
                _ => null
            };
            if (string.Equals(definitionName, name, StringComparison.Ordinal))
            {
                return definition;
            }
        }

        return null;
    }

    private static Dictionary<string, IReadOnlyList<GesEventHandlerNode>> BuildHandlerMap(IReadOnlyList<GesParsedScript> modules)
    {
        var map = new Dictionary<string, IReadOnlyList<GesEventHandlerNode>>(StringComparer.Ordinal);

        foreach (var module in modules)
        {
            foreach (var handler in module.Handlers)
            {
                if (!map.TryGetValue(handler.Message, out var existing))
                {
                    var newHandlers = new List<GesEventHandlerNode>();
                    newHandlers.Add(handler);
                    map[handler.Message] = newHandlers;
                    continue;
                }

                ((List<GesEventHandlerNode>)existing).Add(handler);
            }
        }

        return map;
    }

    // The script records, the catalog's external types and the imported types of schemas; a name of
    // two kinds is validate.duplicateType. The schema type names come out separately, because none has a constructor.
    private static IReadOnlyDictionary<string, GesTypeDefinitionNode> BuildValidationTypeDefinitionMap(IReadOnlyDictionary<string, GesTypeDefinitionNode> scriptTypes, IGesExternalTypeCatalog externalTypes,
        IReadOnlyDictionary<string, GesHandleType> handleTypes, IReadOnlyList<GesSchema> importedSchemas, GesImportResolver imports, IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors, out HashSet<string> schemaTypeNames)
    {
        var schemaTypes = GesSchemaTypeDefinitions.Build(handleTypes, importedSchemas);
        var names = new HashSet<string>(StringComparer.Ordinal);
        schemaTypeNames = names;
        var imported = new List<(string Name, GesTypeDefinitionNode Type, string Kind, GesSourceLocation Place)>(schemaTypes.Count);
        var shipped = new List<(string Name, GesTypeDefinitionNode Type, string Kind, GesSourceLocation Place)>();
        foreach (var (name, type) in schemaTypes) imported.Add((name, type, "schema type", imports.PlaceOf(name)));
        foreach (var (external, isShipped, place) in imports.Externals())
            (isShipped ? shipped : imported).Add((external.Syntax.Name, GesSchemaTypeDefinitions.Build(external, handleTypes), "external type", place));
        if (externalTypes.Types.Count == 0 && imported.Count == 0 && shipped.Count == 0) return scriptTypes;
        var map = new Dictionary<string, GesTypeDefinitionNode>(scriptTypes, StringComparer.Ordinal);
        for (var externalTypeIndex = 0; externalTypeIndex < externalTypes.Types.Count; externalTypeIndex++)
        {
            var externalType = externalTypes.Types[externalTypeIndex];
            if (map.ContainsKey(externalType.Name))
            {
                var module = FindModuleWithType(modules, externalType.Name);
                errors.Add(module, $"Type '{externalType.Name}' is defined both as a script record and an external type", externalType.Name, GesDiagnosticSymbolKind.Type, ValidateDuplicateType);
                continue;
            }

            var fields = new GesTypeFieldDefinitionNode[externalType.Fields.Count];
            for (var index = 0; index < fields.Length; index++)
            {
                var field = externalType.Fields[index];
                fields[index] = new GesTypeFieldDefinitionNode(field.Name, field.TypeName, null, null, null, field.Name);
            }

            map[externalType.Name] = new GesTypeDefinitionNode(externalType.Name, fields)
            {
                ExternalConstructors = externalType.Constructors.Select(static constructor => constructor.Parameters.Select(static parameter => parameter.Name).ToArray()).ToArray()
            };
        }

        // The names of the project's set are unique in it; one of GES's modules may meet one of the project.
        var projectTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in imported) projectTypes.Add(type.Name);
        imported.Sort(static (left, right) => GesText.ScalarComparer.Compare(left.Name, right.Name));
        shipped.Sort(static (left, right) => GesText.ScalarComparer.Compare(left.Name, right.Name));
        imported.AddRange(shipped);
        for (var index = 0; index < imported.Count; index++)
        {
            var (name, type, kind, place) = imported[index];
            if (map.ContainsKey(name))
            {
                var module = FindModuleWithType(modules, name);
                // The import that brought the type is what clashes with the catalog or another import; the record is what clashes with the import.
                if (module is not null) errors.Add(module, $"Type '{name}' is defined both as a script record and an imported {kind}", name, GesDiagnosticSymbolKind.Type, ValidateDuplicateType);
                else
                {
                    var message = index >= imported.Count - shipped.Count && projectTypes.Contains(name) ? $"Type '{name}' is imported both from the schemas and from a module of GES"
                        : $"Type '{name}' is defined both as an external type of the catalog and an imported {kind}";
                    errors.Add(new GesDiagnostic(GesDiagnosticPhase.Validate, ValidateDuplicateType, message, name, GesDiagnosticSymbolKind.Type, place, place.ModuleName));
                }

                continue;
            }

            map[name] = type;
            if (kind == "schema type") names.Add(name);
        }

        return map;
    }

    private static GesParsedScript? FindModuleWithType(IReadOnlyList<GesParsedScript> modules, string name)
    {
        for (var moduleIndex = 0; moduleIndex < modules.Count; moduleIndex++)
        {
            var module = modules[moduleIndex];
            for (var typeIndex = 0; typeIndex < module.TypeDefinitions.Count; typeIndex++)
            {
                if (string.Equals(module.TypeDefinitions[typeIndex].Name, name, StringComparison.Ordinal))
                {
                    return module;
                }
            }
        }

        return null;
    }

    // The imported handle types and the internal ones the sources declare with `handle` (specs/Language.md#internal-stores).
    // A root may be an imported type or another internal type; declarations resolve in any order.
    private static Dictionary<string, GesHandleType> BuildHandleTypeMap(IReadOnlyDictionary<string, GesHandleType> imported, IReadOnlyList<GesParsedScript> modules, Dictionary<string, GesTypeDefinitionNode> typeDefinitions,
        IReadOnlyDictionary<string, GesTypeDefinitionNode> validationTypes, HashSet<string> schemaTypeNames, GesValidationErrors errors)
    {
        var result = new Dictionary<string, GesHandleType>(imported, StringComparer.Ordinal);
        result.TryAdd(GesHandleType.TransactionTypeName, GesHandleType.Transaction);
        result.TryAdd(GesHandleType.ConflictTypeName, GesHandleType.Conflict);
        List<(GesParsedScript Module, GesHandleDefinitionNode Node)>? pending = null;
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var definition in module.HandleDefinitions)
            {
                var name = definition.Name.TrimStart('@');
                if (result.ContainsKey(name) || !declared.Add(name))
                {
                    errors.Add(module, $"Handle type '@{name}' is declared more than once.", definition.Name, GesDiagnosticSymbolKind.Type, ValidateInvalidHandleDeclaration, definition);
                    continue;
                }

                if (!typeDefinitions.TryGetValue(definition.RecordTypeName, out var record))
                {
                    errors.Add(module, $"'@{name}' stores ':{definition.RecordTypeName}', which is no record type of the program.", definition.RecordTypeName, GesDiagnosticSymbolKind.Type, ValidateInvalidHandleDeclaration, definition);
                    continue;
                }

                if (UnstorableField(record, new StoredTypes(typeDefinitions, validationTypes, schemaTypeNames)) is { } field)
                {
                    errors.Add(module, $"'@{name}' cannot store ':{definition.RecordTypeName}': its field '{field}' has no bounded size.", field, GesDiagnosticSymbolKind.Type, ValidateInvalidHandleDeclaration, definition);
                    continue;
                }

                if (PositionalField(record) is { } positional)
                {
                    errors.Add(
                        module,
                        $"'@{name}' cannot store ':{definition.RecordTypeName}': its field '{positional.Name}' is unlabeled, and a store document names every field.",
                        positional.Name,
                        GesDiagnosticSymbolKind.Type,
                        ValidateInvalidHandleDeclaration,
                        definition);
                    continue;
                }

                if (definition.Key is { } key && (key.IsText ? key.MaximumLength is < 1 or > 65535 : key.Minimum > key.Maximum))
                {
                    errors.Add(module, $"The key of '@{name}' has an empty or too large range.", definition.Name, GesDiagnosticSymbolKind.Type, ValidateInvalidHandleDeclaration, definition);
                    continue;
                }

                (pending ??= []).Add((module, definition));
            }
        }

        while (pending is { Count: > 0 })
        {
            var progressed = false;
            for (var index = pending.Count - 1; index >= 0; index--)
            {
                var (_, definition) = pending[index];
                GesHandleType? root = null;
                if (definition.RootName is { } rootName && !result.TryGetValue(rootName.TrimStart('@'), out root)) continue;
                if (root is { Part: not null })
                {
                    progressed = true;
                    var rootModule = pending[index].Module;
                    pending.RemoveAt(index);
                    errors.Add(
                        rootModule,
                        $"'@{definition.Name.TrimStart('@')}' is keyed by '{definition.RootName}', which has a part and is no root.",
                        definition.RootName!,
                        GesDiagnosticSymbolKind.Type,
                        ValidateInvalidHandleDeclaration,
                        definition);
                    continue;
                }

                var key = definition.Key is { } k ? GesHandleType.InternalKey(k.IsText, k.Minimum, k.Maximum, k.MaximumLength) : default;
                var name = definition.Name.TrimStart('@');
                result[name] = GesHandleType.CreateInternal(name, definition.RecordTypeName, key, root, root is not null && definition.Key is not null);
                pending.RemoveAt(index);
                progressed = true;
            }

            if (progressed) continue;
            foreach (var (module, definition) in pending)
                errors.Add(
                    module,
                    $"'@{definition.Name.TrimStart('@')}' is keyed by '{definition.RootName}', which names no handle type or forms a cycle.",
                    definition.RootName!,
                    GesDiagnosticSymbolKind.Type,
                    ValidateInvalidHandleDeclaration,
                    definition);
            break;
        }

        return result;
    }

    // The script records and the schema types a stored record's fields may name.
    private readonly record struct StoredTypes(Dictionary<string, GesTypeDefinitionNode> Records, IReadOnlyDictionary<string, GesTypeDefinitionNode> ValidationTypes, HashSet<string> SchemaTypeNames)
    {
        public bool TryGetValue(string name, out GesTypeDefinitionNode type)
        {
            if (Records.TryGetValue(name, out type!)) return true;
            return SchemaTypeNames.Contains(name) && ValidationTypes.TryGetValue(name, out type!);
        }
    }

    // The first field of a stored record without a bounded size: an unbounded List, a Map, an External value, a schema type
    // field without a script type (a union, an abstract schema, a handle of an undeclared type) or a record containing one,
    // or a record nested deeper than the store type hash and entry bound read (8 levels). Script records and schema types
    // hold only such fields through their declared types, so the check reads those.
    private static string? UnstorableField(GesTypeDefinitionNode record, StoredTypes typeDefinitions, int depth = 0)
    {
        foreach (var field in record.Fields)
        {
            if (field.ComputedExpression is not null) continue;
            if (field.IsTypedList)
            {
                if (field.ListBound <= 0) return field.Name;
                if (typeDefinitions.TryGetValue(field.ElementTypeName!, out var element) && (depth >= 8 || UnstorableField(element, typeDefinitions, depth + 1) is not null)) return field.Name;
                continue;
            }

            var type = field.TypeName;
            if (type is "" or "list" or "map" or "Any" or "handler" or "message" || type.StartsWith("map(", StringComparison.Ordinal) || type.StartsWith("list(", StringComparison.Ordinal)) return field.Name;
            if (typeDefinitions.TryGetValue(type, out var nested) && (depth >= 8 || UnstorableField(nested, typeDefinitions, depth + 1) is not null)) return field.Name;
        }

        return null;
    }

    // The first unlabeled field of a stored record; a store document names every field it writes.
    private static GesTypeFieldDefinitionNode? PositionalField(GesTypeDefinitionNode record)
    {
        foreach (var field in record.Fields)
        {
            if (field.ConstructorLabel == GesMessageSignature.UnlabeledParameterName) return field;
        }

        return null;
    }

    private static Dictionary<string, GesTypeDefinitionNode> BuildTypeDefinitionMap(IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors)
    {
        var map = new Dictionary<string, GesTypeDefinitionNode>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var typeDefinition in module.TypeDefinitions)
            {
                if (!map.TryAdd(typeDefinition.Name, typeDefinition))
                {
                    errors.Add(module, $"Type '{typeDefinition.Name}' is defined more than once", typeDefinition.Name, GesDiagnosticSymbolKind.Type, ValidateDuplicateType, typeDefinition);
                }
            }
        }

        return map;
    }

    private static Dictionary<string, GesPredicateDefinitionNode> BuildPredicateDefinitionMap(IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors)
    {
        var map = new Dictionary<string, GesPredicateDefinitionNode>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var predicateDefinition in module.PredicateDefinitions)
            {
                var signatureId = GesCallableSignatures.Create(predicateDefinition.Name, predicateDefinition.ParameterList);
                if (!map.TryAdd(signatureId, predicateDefinition))
                    errors.Add(module, $"Predicate signature '{signatureId}' is defined more than once", predicateDefinition.Name, Predicate, ValidateDuplicatePredicate, predicateDefinition);
            }
        }

        return map;
    }

    private static Dictionary<string, GesFunctionDefinitionNode> BuildFunctionDefinitionMap(IReadOnlyList<GesParsedScript> modules, GesValidationErrors errors)
    {
        var map = new Dictionary<string, GesFunctionDefinitionNode>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var functionDefinition in module.FunctionDefinitions)
            {
                var signatureId = GesCallableSignatures.Create(functionDefinition.Name, functionDefinition.ParameterList);
                if (!map.TryAdd(signatureId, functionDefinition)) errors.Add(module, $"Function signature '{signatureId}' is defined more than once", functionDefinition.Name, Function, ValidateDuplicateFunction, functionDefinition);
            }
        }

        return map;
    }

    private static Dictionary<string, GesCallableDefinition> BuildCallableDefinitionMap(IReadOnlyDictionary<string, GesPredicateDefinitionNode> predicateDefinitions, IReadOnlyDictionary<string, GesFunctionDefinitionNode> functionDefinitions)
    {
        var map = new Dictionary<string, GesCallableDefinition>(StringComparer.Ordinal);

        foreach (var pair in predicateDefinitions)
        {
            map[pair.Key] = new GesCallableDefinition(pair.Value.Name, pair.Value.ParameterList, pair.Value.Statements, PredicateCall, pair.Value.SourceRange);
        }

        foreach (var pair in functionDefinitions)
        {
            map.TryAdd(pair.Key, new GesCallableDefinition(pair.Value.Name, pair.Value.ParameterList, pair.Value.Statements, FunctionCall, pair.Value.SourceRange, pair.Value.Exported));
        }

        return map;
    }
}
