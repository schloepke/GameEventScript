// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>Checks GES documents against the schemas of a set (specs/Documents.md).</summary>
public static class GesSchemaDocuments
{
    /// <summary>
    /// Checks a GES document against the schema of its header: a type name, or for a file name the one schema of the source
    /// with that name that no other schema of it refers to. <see cref="CheckDocument(GesSchema, string, GesSchemaParameters?)"/> ignores
    /// the header.
    /// </summary>
    /// <param name="set">The set that declares the schema.</param>
    /// <param name="text">The document text.</param>
    /// <param name="parameters">Parameter values; a bound whose parameter has no value is not checked.</param>
    /// <exception cref="ArgumentNullException"><paramref name="set"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">The document is unreadable or breaks its schema; the code is a <c>document.*</c>
    /// code with its position, or a <c>schema.*</c> code when no schema is determined.</exception>
    public static void CheckDocument(this GesSchemaSet set, string text, GesSchemaParameters? parameters = null)
        => set.CheckDocument(text, parameters, GesDocumentLimits.Default);

    /// <summary>Checks a GES document against this schema, whatever its header says.</summary>
    /// <param name="schema">The schema.</param>
    /// <param name="text">The document text.</param>
    /// <param name="parameters">Parameter values; a bound whose parameter has no value is not checked.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schema"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesSchemaException">The document is unreadable or breaks the schema; the code is a <c>document.*</c>
    /// code with its position, or a <c>schema.*</c> code when this is no schema or a parameter value has another kind.</exception>
    public static void CheckDocument(this GesSchema schema, string text, GesSchemaParameters? parameters = null)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        Check(ReadDocument(text, GesDocumentLimits.Default), schema.Declaration, parameters);
    }

    /// <summary>
    /// Finds every error of a GES document against the schema of its header, where
    /// <see cref="CheckDocument(GesSchemaSet, string, GesSchemaParameters?)"/> ends at the first one (specs/Documents.md#all-errors).
    /// </summary>
    /// <param name="set">The set that declares the schema.</param>
    /// <param name="text">The document text.</param>
    /// <param name="parameters">Parameter values; a bound whose parameter has no value is not checked.</param>
    /// <returns>The findings, none for a document that holds.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="set"/> or <paramref name="text"/> is <see langword="null"/>.</exception>
    public static GesDocumentValidation ValidateDocument(this GesSchemaSet set, string text, GesSchemaParameters? parameters = null)
        => set.ValidateDocument(text, parameters, GesDocumentLimits.Default);

    internal static GesDocumentValidation ValidateDocument(this GesSchemaSet set, string text, GesSchemaParameters? parameters, GesDocumentLimits limits)
    {
        try
        {
            set.CheckDocument(text, parameters, limits);
            return GesDocumentValidation.Valid;
        }
        catch (GesSchemaException)
        {
            return Errors(text, syntax => Schema(set, syntax), parameters, limits);
        }
    }

    // As CheckDocument of a schema, which ignores the header.
    internal static GesDocumentValidation ValidateDocument(this GesSchema schema, string text, GesSchemaParameters? parameters = null)
    {
        try
        {
            schema.CheckDocument(text, parameters);
            return GesDocumentValidation.Valid;
        }
        catch (GesSchemaException)
        {
            return Errors(text, _ => schema.Declaration, parameters, GesDocumentLimits.Default);
        }
    }

    // All errors of a document: those of reading it, and of what could be read those of its forms and of its check.
    private static GesDocumentValidation Errors(string text, Func<GesDocumentSyntax, GesResolvedDeclaration> schemaOf, GesSchemaParameters? parameters, GesDocumentLimits limits)
    {
        var syntax = GesDocumentReader.ReadAll(text, names: true, maximumInputScalars: limits.Scalars, maximumItems: limits.Items);
        var errors = new GesDocumentValidation.Collecting(syntax.Lines);
        errors.Add(syntax.Diagnostics);
        if (syntax.Root is not { } root) return errors.Result();
        var unknown = new HashSet<GesDocumentNode>();
        var forms = GesDocumentReading.Errors(syntax.Lines, root, unknown);
        errors.Add(forms);
        // A limit ends the reading.
        if (!syntax.HasReadableHeader || forms is [.., { LimitName: not null }]) return errors.Result();
        GesResolvedDeclaration schema;
        try
        {
            schema = schemaOf(syntax);
            Require(schema);
            if (parameters is not null) GesSchemaBinder.CheckParameters(schema, parameters);
        }
        catch (GesSchemaException exception)
        {
            errors.Add(exception);
            return errors.Result();
        }

        errors.Add(GesSchemaDocumentCheck.Errors(syntax.Lines, root, schema, parameters, unknown, syntax.Broken, out _));
        return errors.Result();
    }

    internal static void CheckDocument(this GesSchemaSet set, string text, GesSchemaParameters? parameters, GesDocumentLimits limits)
    {
        if (set is null) throw new ArgumentNullException(nameof(set));
        var syntax = ReadDocument(text, limits);
        Check(syntax, Schema(set, syntax), parameters);
    }

    // Prints a document whose header names a schema of the set in the recommended layout, the values its fields read by
    // name written bare (specs/Documents.md#recommended-layout). Errors are those of CheckDocument.
    internal static string FormatDocument(this GesSchemaSet set, string text, GesDocumentFormat format, GesDocumentLimits limits)
    {
        var syntax = ReadDocument(text, limits);
        var schema = Schema(set, syntax);
        Check(syntax, schema, null);
        GesSchemaDocumentCheck.Failing(syntax.Lines, syntax.Root!, schema, null, out var chosen);
        var value = GesSchemaValues.DocumentShapes(schema, GesDocumentReading.Read(syntax, out _), chosen);
        return GesDocumentFormatter.PrintChecked(syntax.Schema == GesDocumentSchemaSyntax.Type, syntax.SchemaName, value, schema, syntax.Root!, format);
    }

    private static GesResolvedDeclaration Schema(GesSchemaSet set, GesDocumentSyntax syntax)
        => syntax.Schema == GesDocumentSchemaSyntax.Type ? set.TypeDeclaration(syntax.SchemaName)
            : syntax.Schema == GesDocumentSchemaSyntax.File ? set.RootSchema(syntax.SchemaName)
            : throw new GesSchemaException(Code.UnknownName, "", 0, 0, "The document names no schema.");

    private static GesDocumentSyntax ReadDocument(string text, GesDocumentLimits limits)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        // A schema check reads bare names (specs/Documents.md#type-directed-names).
        var syntax = GesDocumentReader.Read(text, names: true, maximumInputScalars: limits.Scalars, maximumItems: limits.Items);
        try
        {
            // A form that constructs nothing is an error here as well.
            GesDocumentReading.Validate(syntax);
        }
        catch (GesDocumentException exception)
        {
            throw new GesSchemaException(exception.Code, "", exception.Line, exception.Column, GesDocumentDiagnostic.Explain(exception.Code, exception.LimitName, exception.Limit ?? 0));
        }

        return syntax;
    }

    private static void Check(GesDocumentSyntax syntax, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
    {
        Require(schema);
        GesSchemaDocumentCheck.Check(syntax.Lines, syntax.Root!, schema, parameters);
    }

    // A document has a schema that describes one.
    private static void Require(GesResolvedDeclaration schema)
    {
        if (schema.Kind != GesSchemaKind.Schema) throw new GesSchemaException(Code.UnknownName, "", 0, 0, $"'{schema.Name}' is no schema.");
        if (schema.Abstract) throw new GesSchemaException(Code.InvalidAbstract, "", 0, 0, $"'{schema.Name}' is abstract and describes no document.");
        GesSchemaAnchors.CheckRoot(schema);
    }
}
