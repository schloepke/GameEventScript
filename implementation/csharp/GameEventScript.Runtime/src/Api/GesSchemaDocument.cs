// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A GES document read against the schema its header names, as generated models read their documents: the header
/// <c>:Schema(:Name)</c> names one of the expected schemas, the document passes the schema's check, and its entries are the
/// plain value that a model converts. Errors carry their position and field path.
/// </summary>
public sealed class GesSchemaDocument
{
    /// <summary>The code of a document whose header names no expected schema.</summary>
    public const string SchemaMismatch = "document.schemaMismatch";

    private readonly GesDocumentNode _root;
    private readonly string _text;

    private GesSchemaDocument(string schema, GesValue value, GesDocumentNode root, string text)
    {
        Schema = schema;
        Value = value;
        _root = root;
        _text = text;
    }

    /// <summary>Gets the name of the schema the header names, without the leading <c>:</c>.</summary>
    public string Schema { get; }

    /// <summary>Gets the document's entries as a Record of <see cref="Schema"/>, which a model of it converts.</summary>
    public GesValue Value { get; }

    /// <summary>Reads document text whose header names one of the expected schemas and checks it against that schema.</summary>
    /// <param name="schemas">The schema set that declares the expected schemas.</param>
    /// <param name="text">The document text.</param>
    /// <param name="expected">The names of the schemas the header may name, without the leading <c>:</c>.</param>
    /// <returns>The checked document with the schema it names and its entries as a Record.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/>, <paramref name="text"/> or <paramref name="expected"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesDocumentException">The text is no document, its header names no expected schema or one that is no
    /// concrete schema of the set (<see cref="SchemaMismatch"/>), or it breaks the schema, with the <c>document.*</c> code, its position and
    /// the field path.</exception>
    public static GesSchemaDocument Read(GesSchemaSet schemas, string text, params string[] expected)
    {
        if (schemas is null) throw new ArgumentNullException(nameof(schemas));
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (expected is null) throw new ArgumentNullException(nameof(expected));
        var syntax = GesDocumentReader.Read(text, names: true);
        GesValue value = default;
        if (syntax.HasNames) GesDocumentReading.Validate(syntax);
        else value = GesDocumentReading.Read(syntax, out _);
        var named = syntax.Schema == GesDocumentSchemaSyntax.Type ? syntax.SchemaName : null;
        if (named is null || Array.IndexOf(expected, named) < 0)
        {
            var wanted = string.Join(" or ", Array.ConvertAll(expected, name => ":" + name));
            var found = named is null ? "no schema" : ":" + named;
            throw new GesDocumentException(SchemaMismatch, 1, 1, message: $"The document names {found} where {wanted} is expected.");
        }

        // Only a concrete schema of the set describes a document, as for GesSchemaSet.CheckDocument.
        GesResolvedDeclaration declaration;
        try
        {
            declaration = schemas.TypeDeclaration(named);
        }
        catch (GesSchemaException)
        {
            throw new GesDocumentException(SchemaMismatch, 1, 1, message: $"The schema set declares no :{named}.");
        }

        if (declaration.Kind != GesSchemaKind.Schema || declaration.Abstract)
            throw new GesDocumentException(SchemaMismatch, 1, 1, message: $"The document names :{named}, which is no schema that describes a document.");
        if (GesSchemaDocumentCheck.Failing(syntax.Lines, syntax.Root!, declaration, null, out var chosen) is { } failure) throw failure;
        // Bare names have their values once the check gave them.
        if (syntax.HasNames) value = GesDocumentReading.Read(syntax, out _);
        // A failure that its field does not take is a plain nothing (specs/Schemas.md#failures).
        var shaped = GesSchemaValues.KeptFailures(declaration, GesSchemaValues.DocumentShapes(declaration, value, chosen));
        // An added field is a Record of its schema with every default, since no model fills it in; the whole value is then as a store
        // keeps it (specs/Schemas.md#added-fields).
        if (declaration.ReachesOpen)
        {
            try
            {
                shaped = GesSchemaValues.NormalizeState(declaration, shaped, schemas.TypeDeclarations, chosen);
            }
            catch (GesWireException)
            {
                throw new GesDocumentException(SchemaMismatch, 1, 1, message: $"The document does not fit :{named}.");
            }
        }

        return new GesSchemaDocument(named, shaped, syntax.Root!, text);
    }

    /// <summary>
    /// Prints a Record of a schema of the set as document text with the header <c>:Schema(:Name)</c> of its type name, which
    /// <see cref="Read"/> reads back to the same Record, as generated models print their documents: its fields in Record order
    /// in the recommended layout of a checked document, nested records as Maps, the values its fields read by name bare, and a
    /// Box, Poly or Disc of the geometry library as the Map or List a document writes it as (specs/Documents.md#recommended-layout).
    /// Computed fields, which a document never writes, are left out of the Record and of every nested record whose schema is
    /// known, as a decoded value or an internal store's state holds them.
    /// </summary>
    /// <param name="schemas">The schema set that declares the Record's schema.</param>
    /// <param name="record">The Record with its stored fields, as a model's <c>ToStoredValue</c> gives it, and optionally its
    /// computed fields.</param>
    /// <param name="format">The layout options; the defaults when <see langword="null"/>.</param>
    /// <returns>LF-terminated document text with the schema header first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="record"/> is no Record of a concrete schema of the set, holds a key
    /// its schema, or an open one in it, has neither a stored nor a computed field for, or holds a value without readable literal text, such as another External value.</exception>
    public static string Print(GesSchemaSet schemas, GesValue record, GesDocumentFormat? format = null)
    {
        if (schemas is null) throw new ArgumentNullException(nameof(schemas));
        if (record.ObjectValue is not GesCustomObject custom || !GesDocumentSchema.IsRecordTypeName(custom.TypeName))
            throw new ArgumentException("A document of a schema prints a Record of that schema.", nameof(record));
        GesResolvedDeclaration declaration;
        try
        {
            declaration = schemas.TypeDeclaration(custom.TypeName);
        }
        catch (GesSchemaException)
        {
            throw new ArgumentException($"The schema set declares no :{custom.TypeName}.", nameof(record));
        }

        if (declaration.Kind != GesSchemaKind.Schema || declaration.Abstract)
            throw new ArgumentException($":{custom.TypeName} is no schema that describes a document.", nameof(record));
        for (var index = 0; index < custom.Map.Length; index++)
        {
            var key = custom.Map.KeyAt(index);
            if (!GesText.IsFieldName(key)) throw new ArgumentException("A document Record needs field names as keys.", nameof(record));
            // Reading rejects a field the schema does not declare, so printing does too; computed fields are left out.
            if (Array.Find(declaration.Fields, field => field.Name == key) is null && !GesDocumentFormatter.IsComputed(declaration, key))
                throw new ArgumentException($":{custom.TypeName} declares no field '{key}'.", nameof(record));
        }
        // The same at any depth for the open schemas, so that no field another set added prints as one nobody can read.
        if (GesSchemaValues.HoldsAdded(declaration, in record, unknown: true))
            throw new ArgumentException($"The :{custom.TypeName} holds a field that an open schema of the set does not have.", nameof(record));
        if (!GesDocumentFormatter.IsPrintable(in record, handles: true, geometry: true))
            throw new ArgumentException("A document cannot contain External values other than geometry, Dice rolls below 1, Records without a type name or Handlers of a system endpoint.", nameof(record));
        return GesDocumentFormatter.PrintChecked(true, custom.TypeName, record, declaration, null, format ?? new GesDocumentFormat());
    }

    /// <summary>
    /// Places an error of converting <see cref="Value"/> into a model at the value of its path in the document: the deepest
    /// entry the path names, and a List for an element of it, since paths name no index.
    /// </summary>
    /// <param name="error">The conversion error.</param>
    /// <returns>A document error with the error's code and path, located at the line and column of that value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    public GesDocumentException Locate(GesWireException error)
    {
        if (error is null) throw new ArgumentNullException(nameof(error));
        var node = _root;
        foreach (var segment in error.Path.Split('.'))
        {
            var end = segment.IndexOfAny(['[', ':']);
            var name = end < 0 ? segment : segment.Substring(0, end);
            if (Entries(node) is not { } entries) break;
            var index = Array.IndexOf(entries.Labels, name);
            if (index < 0) break;
            node = entries.Children[index];
            if (segment.IndexOf('[') >= 0) break;
        }

        var (line, column) = GesDocumentSyntax.Location(_text, node.Start);
        return new GesDocumentException(error.Code, line, column, path: error.Path, message: $"{error.Message} at line {line}, column {column}.");
    }

    // The entries of a Map, of a Record form, or of the record a checked block or lone word spells.
    internal static GesDocumentNode? Entries(GesDocumentNode node)
    {
        if (node.Kind is GesDocumentNodeKind.Block or GesDocumentNodeKind.Name && node.Resolved is { Kind: GesDocumentNodeKind.Map } record) return record;
        if (node.Kind == GesDocumentNodeKind.Map) return node;
        if (node.Kind != GesDocumentNodeKind.Form || node.Name != "record" || GesLiteralForms.Positions("record", node.Labels) is not { } positions) return null;
        var fields = node.Children[Array.IndexOf(positions, 1)];
        return fields.Kind == GesDocumentNodeKind.Map ? fields : null;
    }
}
