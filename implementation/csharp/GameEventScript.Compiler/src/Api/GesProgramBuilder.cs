// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Compiler;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// Compiles source text into immutable Programs using the optional GameEventScript.Compiler package.
/// </summary>
public sealed class GesProgramBuilder
{
    private readonly GesScriptValidator _validator = new();

    // Whether a validation keeps what it read, for the help of an editor.
    internal bool KeepAnalysis
    {
        set => _validator.KeepAnalysis = value;
    }

    private GesCompileOptions _options = new();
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
    /// Gives the compiler the schemas that imports name, those written in the sources and those of <see cref="WithImports"/>
    /// (specs/Language.md#imports). A compilation has one set; a later call replaces it and its open list. The set alone brings
    /// nothing into the sources. The modules <c>ges.geometry</c> and <c>ges.host</c> need no set. Neither a host nor an extension registry is needed to compile with it.
    /// </summary>
    /// <param name="schemas">The schema set.</param>
    /// <param name="open">What the sources may import themselves, each entry spelled as an import without the word <c>import</c>, such as
    /// <c>engine.damage</c>, <c>@Target</c> or <c>inbound DamageEvents leading (drone)</c>. An entry opens exactly what the same import
    /// brings. <see langword="null"/> opens everything, the modules that GES ships included, unless a standard import names a set of imports
    /// (<see cref="GesSchemaSet.ImportSets"/>): then the sets say what is open. A list, also an empty one that opens nothing, replaces what they
    /// say. An entry with an error is found by <see cref="Validate"/> at source <c>open</c>, its line being the place in the list.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/> or an element of <paramref name="open"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An element of <paramref name="open"/> contains an unpaired surrogate.</exception>
    public GesProgramBuilder WithSchemas(GesSchemaSet schemas, IEnumerable<string>? open = null)
    {
        _validator.WithSchemas(schemas, open);
        return this;
    }

    /// <summary>
    /// Adds standard imports, which count as if every source had written them (specs/Language.md#imports). Each is spelled as an import without
    /// the word <c>import</c>: <c>engine.damage</c>, <c>:SensorContact, @Target from engine.perception</c> or
    /// <c>inbound DamageEvents leading (drone)</c>. The name of a set of imports, such as <c>DroneScripts</c>, stands for what its block in the
    /// schemas lists (specs/Schemas.md#sets-of-imports); errors in it are located there. They are not bound by the open list of
    /// <see cref="WithSchemas"/>. An error in one is found by <see cref="Validate"/> at source <c>imports</c>, its line being the place among all standard imports.
    /// </summary>
    /// <param name="imports">The imports, added to those of earlier calls.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="imports"/> or one of its elements is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An element contains an unpaired surrogate.</exception>
    public GesProgramBuilder WithImports(params string[] imports)
    {
        _validator.WithImports(imports);
        return this;
    }

    // Gives the compiler a second set, with the messages that a tool exchanges with every script, such as `ges.cli`. It stands beside that of
    // WithSchemas, which is searched first, and brings nothing by itself either.
    internal GesProgramBuilder WithHostSchemas(GesSchemaSet schemas)
    {
        _validator.WithHostSchemas(schemas);
        return this;
    }

    /// <summary>
    /// Says how the validation judges the messages that the sources exchange with the host and with each other (specs/Language.md#message-checks):
    /// a handler that no message reaches (<see cref="GesDiagnosticCodes.ValidateUnreachableHandler"/>) and a send that nothing takes
    /// (<see cref="GesDiagnosticCodes.ValidateUndeliverableSend"/>). Without this call they are warnings. The compiled Program is the same at every level.
    /// </summary>
    /// <param name="strictness">Whether a finding is an error, a warning or none.</param>
    /// <returns>The current builder instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="strictness"/> is no defined value.</exception>
    public GesProgramBuilder WithMessageStrictness(GesMessageStrictness strictness)
    {
        _validator.WithMessageStrictness(strictness);
        return this;
    }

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
        _validator.WithHandleAccess(access, names);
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
        _validator.WithEnumerableHandleTypes(names);
        return this;
    }

    /// <summary>
    /// The warnings of the last <see cref="Validate"/> or <see cref="Compile(GesCompileOptions?)"/> call, in report order; empty before the first
    /// call. They are there after a failed compilation too.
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
        _validator.AddScript(text, sourceName);
        return this;
    }

    /// <summary>
    /// Checks the sources with their imports and finds every error and warning at once. It never throws for what the sources, the open list or
    /// the standard imports contain. What one error explains is not reported beside it (specs/Diagnostics.md#hidden-findings).
    /// </summary>
    /// <returns>The findings, and what <see cref="Compile(GesScriptValidation, GesCompileOptions?)"/> needs to compile the sources as they are now.</returns>
    public GesScriptValidation Validate()
    {
        var validation = _validator.Validate();
        var warnings = new List<GesDiagnostic>();
        foreach (var diagnostic in validation.Diagnostics)
            if (diagnostic.Severity == GesDiagnosticSeverity.Warning) warnings.Add(diagnostic);
        _warnings = warnings.ToArray();
        return validation;
    }

    /// <summary>
    /// Validates and compiles the configured GameEventScript sources into GameEventScript bytecode.
    /// </summary>
    /// <param name="options">Optional compilation options that specify settings for bytecode generation.</param>
    /// <returns>The generated GameEventScript bytecode.</returns>
    /// <exception cref="GesCompileException">
    /// Thrown with every error that <see cref="Validate"/> finds, without its warnings, or as
    /// <see cref="Compile(GesScriptValidation, GesCompileOptions?)"/> says.
    /// </exception>
    public GameEventScriptProgram Compile(GesCompileOptions? options = null) => Compile(Validate(), options);

    /// <summary>
    /// Compiles what <see cref="Validate"/> checked, without checking it again. Later changes of this builder, except for the options, have no effect on it.
    /// </summary>
    /// <param name="validation">A result of this builder's <see cref="Validate"/>.</param>
    /// <param name="options">Optional compilation options that specify settings for bytecode generation.</param>
    /// <returns>The generated GameEventScript bytecode.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="validation"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="validation"/> comes from another builder.</exception>
    /// <exception cref="GesCompileException">
    /// Thrown with the errors of <paramref name="validation"/>, if it has any. A valid source fails only when the whole Program exceeds a limit
    /// of its format (<see cref="GesDiagnosticCodes.CompileNumericLimitExceeded"/>) or its inline assembly is wrong
    /// (<see cref="GesDiagnosticCodes.CompileInvalidAssembly"/>, <see cref="GesDiagnosticCodes.CompileUnresolvedSymbol"/>).
    /// </exception>
    public GameEventScriptProgram Compile(GesScriptValidation validation, GesCompileOptions? options = null) => GesCompiler.Compile(Module(validation), options ?? _options);

    // The optimized model of the sources, for tests and measurements of the steps behind the validation.
    internal GesSyntaxTreeModule BuildModule() => Module(Validate());

    private GesSyntaxTreeModule Module(GesScriptValidation validation)
    {
        if (!ReferenceEquals((validation ?? throw new ArgumentNullException(nameof(validation))).Validator, _validator)) throw new ArgumentException("The validation comes from another builder.", nameof(validation));
        if (validation.Module is { } module) return GesAstOptimizer.Optimize(module);
        var errors = new List<GesDiagnostic>();
        foreach (var diagnostic in validation.Diagnostics)
            if (diagnostic.Severity == GesDiagnosticSeverity.Error) errors.Add(diagnostic);
        throw new GesCompileException(errors);
    }
}
