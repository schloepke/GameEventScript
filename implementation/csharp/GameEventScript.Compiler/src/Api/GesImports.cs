// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;

namespace GameEventScript.Api;

/// <summary>A message that an import brings, in the direction the import names (specs/Language.md#imports).</summary>
public sealed class GesImportedMessage
{
    internal GesImportedMessage(GesSchema schema, bool isPartial, IReadOnlyList<string> leading, bool isByName)
    {
        Schema = schema;
        IsPartial = isPartial;
        IsByName = isByName;
        Leading = new GesReadOnlyArray<string>(leading);
        var labels = new List<string>(leading);
        labels.AddRange(Labels(schema));
        Signature = GesMessageSignature.Create(schema.Name, labels);
    }

    /// <summary>Gets the declaration: a message, or a message set with parameters, whose envelope message is imported.</summary>
    public GesSchema Schema { get; }

    /// <summary>Gets the signature with which the message arrives or is sent: the labels of <see cref="Leading"/>, then the declared ones. An
    /// unlabeled argument is <c>_</c>, and the envelope message of a set ends with <c>message</c>.</summary>
    public GesMessageSignature Signature { get; }

    /// <summary>Gets whether the host delivers the message with just the arguments a handler names, written <c>partial</c>; always false for an
    /// outbound message.</summary>
    public bool IsPartial { get; }

    /// <summary>Gets the labels of the arguments the host puts before the declared ones, written <c>leading (...)</c>; empty for an outbound
    /// message.</summary>
    public IReadOnlyList<string> Leading { get; }

    /// <summary>Gets whether the host takes the message with any arguments, written <c>by name</c>; always false for an inbound message.</summary>
    public bool IsByName { get; }

    // The labels of a declared message as its own signature has them.
    internal static List<string> Labels(GesSchema schema)
    {
        var labels = new List<string>();
        foreach (var field in schema.Fields) labels.Add(field.IsUnlabeled ? GesMessageSignature.UnlabeledParameterName : field.Name);
        if (schema.Kind == GesSchemaKind.Messages) labels.Add(GesSchemaValues.MessageLabel);
        return labels;
    }

    // The import as a script writes it, such as `inbound Hit partial leading (drone)`.
    internal static string Text(bool inbound, string name, bool isPartial, IReadOnlyList<string> leading, bool isByName)
    {
        var text = new StringBuilder(inbound ? "inbound " : "outbound ").Append(name);
        if (isPartial) text.Append(" partial");
        if (leading.Count > 0) text.Append(" leading (").Append(string.Join(", ", leading)).Append(')');
        if (isByName) text.Append(" by name");
        return text.ToString();
    }

    /// <summary>Returns the import as a script writes it, such as <c>Hit partial leading (drone)</c>, without its direction.</summary>
    /// <returns>The message name with <c>partial</c>, <c>leading (...)</c> and <c>by name</c>, if they apply.</returns>
    public override string ToString() => Text(true, Schema.Name, IsPartial, Leading, IsByName).Substring("inbound ".Length);
}

/// <summary>
/// What the imports of a compilation bring, those written in its sources and those of the host together (specs/Language.md#imports).
/// Declarations stand in the order of the schema set, and behind them those of the modules that GES ships.
/// </summary>
public sealed class GesImports
{
    internal static readonly GesImports Empty = new([], [], [], [], [], []);

    internal GesImports(IReadOnlyList<GesSchema> schemas, IReadOnlyList<GesExternalDeclaration> externalTypes, IReadOnlyList<GesHandleType> handleTypes, IReadOnlyList<GesExtensionDeclaration> extensions,
        IReadOnlyList<GesImportedMessage> inbound, IReadOnlyList<GesImportedMessage> outbound)
    {
        Schemas = new GesReadOnlyArray<GesSchema>(schemas);
        ExternalTypes = new GesReadOnlyArray<GesExternalDeclaration>(externalTypes);
        HandleTypes = new GesReadOnlyArray<GesHandleType>(handleTypes);
        Extensions = new GesReadOnlyArray<GesExtensionDeclaration>(extensions);
        Inbound = new GesReadOnlyArray<GesImportedMessage>(inbound);
        Outbound = new GesReadOnlyArray<GesImportedMessage>(outbound);
    }

    /// <summary>Gets the schemas and projections a script may name, those that imported ones reach included.</summary>
    public IReadOnlyList<GesSchema> Schemas { get; }

    /// <summary>Gets the external types a script may name, those that imported ones reach included.</summary>
    public IReadOnlyList<GesExternalDeclaration> ExternalTypes { get; }

    /// <summary>Gets the handle types a script may name, their roots included.</summary>
    public IReadOnlyList<GesHandleType> HandleTypes { get; }

    /// <summary>Gets the imported extension functions and predicates.</summary>
    public IReadOnlyList<GesExtensionDeclaration> Extensions { get; }

    /// <summary>Gets the messages the host delivers.</summary>
    public IReadOnlyList<GesImportedMessage> Inbound { get; }

    /// <summary>Gets the messages the host accepts, by <c>emit</c> or <c>publish</c> alike.</summary>
    public IReadOnlyList<GesImportedMessage> Outbound { get; }
}
