// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesDocumentDiagnostic;

namespace GameEventScript.Runtime;

// Builds the value of a document that the Syntax reader has read; explicit forms construct here.
internal static class GesDocumentReading
{
    /// <exception cref="GesDocumentException">The text is not a valid document or exceeds a literal parsing limit.</exception>
    internal static GesValue Read(string text, out GesDocumentSchema? schema) => Read(text, GesDocumentReader.Read(text), out schema);

    /// <summary>Builds the value of a document whose text the Syntax reader has already read into <paramref name="syntax"/>.</summary>
    /// <exception cref="GesDocumentException">The text is not a valid document or exceeds a literal parsing limit.</exception>
    internal static GesValue Read(string text, GesDocumentSyntax syntax, out GesDocumentSchema? schema)
    {
        if (syntax.Diagnostic is { } diagnostic)
            throw Error(text, diagnostic.Code, diagnostic.Start, diagnostic.LimitName, diagnostic.LimitName is null ? null : diagnostic.LimitValue);
        schema = syntax.Schema switch
        {
            GesDocumentSchemaSyntax.Type => new GesDocumentSchema(GesDocumentSchemaKind.Type, syntax.SchemaName),
            GesDocumentSchemaSyntax.File => new GesDocumentSchema(GesDocumentSchemaKind.File, syntax.SchemaName),
            _ => null
        };
        return Entries(text, syntax.Root!, schema is { Kind: GesDocumentSchemaKind.Type } type ? type.Name : null);
    }

    /// <summary>Builds the value of a Map node of document entries: a Map, or a Record of the named type.</summary>
    /// <exception cref="GesDocumentException">A literal is invalid or exceeds a parsing limit.</exception>
    internal static GesValue Entries(string text, GesDocumentNode root, string? recordType)
    {
        GesValue map;
        try
        {
            map = GesLiteralEvaluation.EvaluateDocument(Value(root), out var invalidOffset)
                ?? throw Error(text, Code.InvalidLiteral, invalidOffset);
        }
        catch (GesLiteralLimitException exception)
        {
            throw Error(text, Code.LimitExceeded, exception.Offset, exception.LimitName, exception.Limit);
        }
        if (recordType is null) return map;
        var fields = map.AsMap()!;
        var keys = new string[fields.Length];
        var values = new GesValue[fields.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = fields.KeyAt(i);
            values[i] = fields.ValueAt(i);
        }
        return GesValue.GesRecord(recordType, keys, values);
    }

    private static GesDocumentException Error(string text, string code, int offset, string? limitName = null, int? limit = null)
    {
        var (line, column) = GesDocumentSyntax.Location(text, offset);
        return new GesDocumentException(code, line, column, limitName, limit);
    }

    // The value an explicit form of a readable document constructs, as the node a schema check reads. Forms a check accepts
    // by their type stay forms; every position inside the result is that of the form.
    internal static GesDocumentNode Resolve(GesDocumentNode form)
    {
        var fields = GesLiteralEvaluation.EvaluateDocument(Value(GesDocumentNode.Map(["v"], [form])), out _)!.Value.AsMap()!;
        return Node(fields.Length == 0 ? GesValue.GesNothing() : fields.ValueAt(0), form.Start);
    }

    private static GesDocumentNode Node(GesValue value, int start)
    {
        var node = value.ValueKind switch
        {
            GesBytecodeTypeKind.Nothing => GesDocumentNode.NothingValue(),
            GesBytecodeTypeKind.Boolean => GesDocumentNode.BooleanValue(value.AsBoolean()),
            GesBytecodeTypeKind.Integer => GesDocumentNode.NumberValue(GesNumberLiteral.Integer(value.AsInteger(), value.ValueUnit)),
            GesBytecodeTypeKind.Float => GesDocumentNode.NumberValue(GesNumberLiteral.Float(value.AsNumeric, value.ValueUnit)),
            GesBytecodeTypeKind.Percentage => GesDocumentNode.NumberValue(GesNumberLiteral.Percentage(value.AsNumeric)),
            GesBytecodeTypeKind.Text => GesDocumentNode.Text(value.AsText()),
            GesBytecodeTypeKind.Tag => GesDocumentNode.Tag(value.AsText()),
            GesBytecodeTypeKind.Vector => GesDocumentNode.Spatial(false, value.X, value.Y, value.Z, value.ValueUnit),
            GesBytecodeTypeKind.Point => GesDocumentNode.Spatial(true, value.X, value.Y, value.Z, value.ValueUnit),
            GesBytecodeTypeKind.Dice => GesDocumentNode.Dice(value.AsDice()),
            GesBytecodeTypeKind.Bytes => GesDocumentNode.BytesValue(value.AsBytes().ToArray()),
            GesBytecodeTypeKind.List => GesDocumentNode.List(Nodes(value.AsList(), start)),
            GesBytecodeTypeKind.Map => MapNode(value.AsMap()!, start),
            GesBytecodeTypeKind.Handle => GesDocumentNode.Handle(value.Handle!.ToString()),
            // A date and time value is the form of its ISO text, which a schema check reads like the quoted text.
            var kind when GesValue.IsTemporal(kind) => GesDocumentNode.Form(GesLiteralForms.FormName(GesValue.TemporalTypeName(kind)), ["_"], [GesDocumentNode.Text(value.TemporalIso)], start),
            GesBytecodeTypeKind.Custom when value.CustomTypeName is { } name => GesDocumentNode.Form("record", ["_", "_"], [GesDocumentNode.Text(name), MapNode(value.AsMap()!, start)], start),
            _ => GesDocumentNode.Form(value.ValueKind.ToString().ToLowerInvariant(), [], [], start)
        };
        node.Start = start;
        return node;
    }

    private static GesDocumentNode[] Nodes(GesValueSlice values, int start)
    {
        var nodes = new GesDocumentNode[values.Length];
        for (var i = 0; i < nodes.Length; i++) nodes[i] = Node(values[i], start);
        return nodes;
    }

    private static GesDocumentNode MapNode(GesValueMap fields, int start)
    {
        var keys = new string[fields.Length];
        var values = new GesDocumentNode[fields.Length];
        var offsets = new int[fields.Length];
        var handleKeys = fields.HasHandleKeys ? new bool[fields.Length] : null;
        for (var i = 0; i < keys.Length; i++)
        {
            keys[i] = fields.KeyAt(i);
            values[i] = Node(fields.ValueAt(i), start);
            offsets[i] = start;
            if (handleKeys is not null) handleKeys[i] = i >= fields.TextKeyCount;
        }
        return GesDocumentNode.Map(keys, values, offsets, handleKeys);
    }

    // Scalars become values; Maps, forms and messages become literal nodes for document evaluation.
    private static GesValue Value(GesDocumentNode node)
    {
        switch (node.Kind)
        {
            case GesDocumentNodeKind.Text: return GesValue.GesText(node.Name);
            case GesDocumentNodeKind.Boolean: return GesValue.GesBoolean(node.Boolean);
            case GesDocumentNodeKind.Nothing: return GesValue.GesNothing();
            case GesDocumentNodeKind.Tag: return GesValue.GesTag(node.Name);
            case GesDocumentNodeKind.Number: return GesTextNumberCast.Value(node.Number)!.Value;
            case GesDocumentNodeKind.Vector: return GesValue.GesVector(node.X, node.Y, node.Z, node.Unit);
            case GesDocumentNodeKind.Point: return GesValue.GesPoint(node.X, node.Y, node.Z, node.Unit);
            case GesDocumentNodeKind.Dice:
            {
                var dice = new GesValue();
                dice.SetDice(node.Rolls);
                return dice;
            }
            case GesDocumentNodeKind.Bytes:
            {
                var bytes = new GesValue();
                bytes.SetBytes(node.Bytes);
                return bytes;
            }
            case GesDocumentNodeKind.List:
            {
                var list = new GesValue();
                list.SetList(Values(node.Children));
                return list;
            }
            case GesDocumentNodeKind.Map: return new GesLiteralNode("@map", node.Labels, Values(node.Children), Keys: MapKeys(node)).Value;
            case GesDocumentNodeKind.Handle: return GesValue.GesHandle(GameEventScript.Api.GesHandle.Parse(node.Name));
            case GesDocumentNodeKind.Form: return new GesLiteralNode(node.Name, node.Labels, Values(node.Children), null, node.Offset).Value;
            case GesDocumentNodeKind.Message: return new GesLiteralNode("@message:" + node.Name, node.Labels, Values(node.Children), null, node.Offset).Value;
            case GesDocumentNodeKind.Handler: return GesValue.GesHandler(GesMessageSignature.Create(node.Name, node.Labels));
            case GesDocumentNodeKind.TypeValue: return GesValue.GesType(GesTypeReference.Parse(node.Name));
            case GesDocumentNodeKind.HandlerSet:
            {
                var signatures = new GesMessageSignature[node.Children.Length];
                for (var i = 0; i < signatures.Length; i++) signatures[i] = GesMessageSignature.Create(node.Children[i].Name, node.Children[i].Labels);
                return GesValue.GesHandlerSet(signatures);
            }
            // A bare name has the value a schema check gave it; until then it stands for nothing.
            case GesDocumentNodeKind.Name: return node.Resolved is { } resolved ? Value(resolved) : GesValue.GesNothing();
            // A block has the value of the record the check gave it; until then its parts are read, so that their forms
            // construct, and stand for a List of them (specs/Documents.md#blocks).
            case GesDocumentNodeKind.Block:
            {
                if (node.Resolved is { } record) return Value(record);
                var parts = new List<GesValue>();
                if (node.Positional is { } positional) parts.Add(Value(positional));
                foreach (var child in node.Children) parts.Add(Value(child));
                if (node.Body is { } body) parts.Add(Value(body));
                var list = new GesValue();
                list.SetList(parts.ToArray());
                return list;
            }
            // A store replaces every reference by its handle before a value is built.
            default: throw new InvalidOperationException($"A {node.Kind} node has no value.");
        }
    }

    // The keys of a Map with handle keys as values, or null when every key is a Text.
    private static GesValue[]? MapKeys(GesDocumentNode node)
    {
        if (node.HandleKeys.Length == 0) return null;
        var keys = new GesValue[node.Labels.Length];
        for (var i = 0; i < keys.Length; i++)
            keys[i] = node.IsHandleKey(i) ? GesValue.GesHandle(GameEventScript.Api.GesHandle.Parse(node.Labels[i])) : GesValue.GesText(node.Labels[i]);
        return keys;
    }

    private static GesValue[] Values(GesDocumentNode[] nodes)
    {
        var values = new GesValue[nodes.Length];
        for (var i = 0; i < values.Length; i++) values[i] = Value(nodes[i]);
        return values;
    }
}
