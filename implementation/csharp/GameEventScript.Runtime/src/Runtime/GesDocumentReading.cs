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
    /// <summary>Builds the value of a document that the Syntax reader has already read.</summary>
    /// <exception cref="GesDocumentException">The text is not a valid document or exceeds a literal parsing limit.</exception>
    internal static GesValue Read(GesDocumentSyntax syntax, out GesDocumentSchema? schema)
    {
        Require(syntax);
        schema = syntax.Schema switch
        {
            GesDocumentSchemaSyntax.Type => new GesDocumentSchema(GesDocumentSchemaKind.Type, syntax.SchemaName),
            GesDocumentSchemaSyntax.File => new GesDocumentSchema(GesDocumentSchemaKind.File, syntax.SchemaName),
            _ => null
        };
        return Entries(syntax.Lines, syntax.Root!, schema is { Kind: GesDocumentSchemaKind.Type } type ? type.Name : null);
    }

    /// <summary>Finds what reading the value of a document would report, without building it.</summary>
    /// <exception cref="GesDocumentException">The text is not a valid document or exceeds a literal parsing limit.</exception>
    internal static void Validate(GesDocumentSyntax syntax)
    {
        Require(syntax);
        Validate(syntax.Lines, syntax.Root!);
    }

    private static void Require(GesDocumentSyntax syntax)
    {
        if (syntax.Diagnostic is { } diagnostic)
            throw Error(syntax.Lines, diagnostic.Code, diagnostic.Start, diagnostic.LimitName, diagnostic.LimitName is null ? null : diagnostic.LimitValue);
    }

    /// <summary>Builds the value of a Map node of document entries: a Map, or a Record of the named type.</summary>
    /// <exception cref="GesDocumentException">A literal is invalid or exceeds a parsing limit.</exception>
    internal static GesValue Entries(GesDocumentLines lines, GesDocumentNode root, string? recordType)
    {
        var map = new Building(lines).Value(root);
        if (recordType is null) return map;
        var record = new GesValue();
        record.SetRecord(recordType, map.AsMap()!);
        return record;
    }

    /// <summary>Finds what building the value of the entries would report, for a document whose value is built only after a schema
    /// check gave its bare names theirs.</summary>
    /// <exception cref="GesDocumentException">A literal is invalid or exceeds a parsing limit.</exception>
    internal static void Validate(GesDocumentLines lines, GesDocumentNode root) => new Building(lines).Validate(root);

    /// <summary>Finds everything that building the value of the entries would report, in reading order. A form with an error, or with a part that
    /// could not be read, is added to `unknown`; only a Record or failure stays one that a check can look into.</summary>
    internal static List<GesDocumentDiagnostic> Errors(GesDocumentLines lines, GesDocumentNode root, HashSet<GesDocumentNode> unknown)
    {
        var errors = new List<GesDocumentDiagnostic>();
        new Building(lines, unknown, errors).Collect(root);
        return errors;
    }

    private static GesDocumentException Error(GesDocumentLines lines, string code, int offset, string? limitName = null, int? limit = null)
    {
        var (line, column) = lines.Location(offset);
        return new GesDocumentException(code, line, column, limitName, limit);
    }

    // The value an explicit form of a readable document constructs, as the node a schema check reads. Forms a check accepts
    // by their type stay forms; every position inside the result is that of the form.
    internal static GesDocumentNode Resolve(GesDocumentNode form) => Node(new Building(null).Value(form), form.Start);

    private static GesDocumentNode Node(GesValue value, int start)
    {
        var node = value.ValueKind switch
        {
            // A schema check reads a failure without its alternative as a plain nothing (specs/Schemas.md#failures).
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

    // Builds values with the one total of materialized Range items a document has. Explicit forms construct after their arguments, so
    // the first error is the first one in that order. Without lines every form is known to construct.
    private sealed class Building(GesDocumentLines? lines)
    {
        private static readonly int MaxRangeItems = new GesRuntimeLimits().MaxRangeItems;

        // What `Collect` found, null where the first error is thrown, and the values of the forms inside the one it constructs.
        private readonly List<GesDocumentDiagnostic>? _errors;
        private readonly HashSet<GesDocumentNode>? _unknown;
        private readonly Dictionary<GesDocumentNode, GesValue>? _forms;

        internal Building(GesDocumentLines lines, HashSet<GesDocumentNode> unknown, List<GesDocumentDiagnostic> errors)
            : this(lines)
        {
            _unknown = unknown;
            _errors = errors;
            _forms = [];
        }

        // Constructs each form of a value whose arguments hold, and returns whether the whole value does. A limit ends it.
        internal bool Collect(GesDocumentNode node)
        {
            // A reference is left where an unreadable header hides what the document is.
            var holds = node.Kind is not (GesDocumentNodeKind.Error or GesDocumentNodeKind.Reference);
            if (node.Positional is { } positional) holds &= Collect(positional);
            foreach (var child in node.Children) holds &= Collect(child);
            if (node.Body is { } body) holds &= Collect(body);
            if (node.Kind is not (GesDocumentNodeKind.Form or GesDocumentNodeKind.Message) || _errors!.Count > 0 && _errors[_errors.Count - 1].LimitName is not null) return holds;
            if (holds)
            {
                var found = _errors.Count;
                var value = Value(node);
                if (_errors.Count == found)
                {
                    _forms![node] = value;
                    return true;
                }
            }
            else if (node.Kind == GesDocumentNodeKind.Form && node.Name is "record" or "failure")
            {
                return false;
            }

            _unknown!.Add(node);
            return false;
        }

        private long _rangeItems;

        internal GesValue Value(GesDocumentNode node)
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
                case GesDocumentNodeKind.List: return List(Values(node.Children));
                case GesDocumentNodeKind.Map:
                {
                    var map = new GesValue();
                    var values = Values(node.Children);
                    map.SetMap(node.HandleKeys.Length > 0 ? GesValueMap.FromKeyValues(Keys(node), values)! : GesValueMap.OfUnique(node.Labels, values));
                    return map;
                }
                case GesDocumentNodeKind.Handle: return GesValue.GesHandle(GameEventScript.Api.GesHandle.Parse(node.Name));
                case GesDocumentNodeKind.Form: return _forms?.TryGetValue(node, out var constructed) == true ? constructed : Form(node);
                case GesDocumentNodeKind.Message:
                {
                    var arguments = new GesMessageArgument[node.Children.Length];
                    for (var i = 0; i < arguments.Length; i++) arguments[i] = new GesMessageArgument(node.Labels[i], Value(node.Children[i]));
                    return GesValue.GesMessage(GameEventScriptMessage.Create(node.Name, arguments));
                }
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
                    return List(parts.ToArray());
                }
                // A store replaces every reference by its handle before a value is built.
                default: throw new InvalidOperationException($"A {node.Kind} node has no value.");
            }
        }

        // Only a form fails to construct, and only a text read from a source that is no valid Unicode is refused.
        internal void Validate(GesDocumentNode node)
        {
            switch (node.Kind)
            {
                case GesDocumentNodeKind.Form:
                case GesDocumentNodeKind.Message:
                    Value(node);
                    return;
                case GesDocumentNodeKind.Text:
                    GesText.RequireValidUnicode(node.Name, "text");
                    return;
                case GesDocumentNodeKind.Map:
                    foreach (var key in node.Labels) GesText.RequireValidUnicode(key, "keys");
                    break;
                case GesDocumentNodeKind.Block when node.Positional is { } positional:
                    Validate(positional);
                    break;
            }

            foreach (var child in node.Children) Validate(child);
            if (node.Body is { } body) Validate(body);
        }

        private GesValue Form(GesDocumentNode node)
        {
            var arguments = Values(node.Children);
            if (node.Name == "list" && arguments.Length == 1 && arguments[0].Kind == GesBytecodeTypeKind.Range)
            {
                // A document materializes at most MaxRangeItems Range items into Lists in total, not only per Range.
                var count = arguments[0].CollectionCount;
                if (count > MaxRangeItems - _rangeItems) return Fails(node, Code.LimitExceeded, nameof(GesRuntimeLimits.MaxRangeItems), MaxRangeItems);
                _rangeItems += count;
            }

            var value = GesDataConstruction.Create(node.Name, node.Labels, arguments, null, null);
            // Only `:Nothing(...)` and `:Failure(...)` construct a nothing on purpose.
            if (value.Kind == GesBytecodeTypeKind.Nothing && node.Name != "nothing" && !(node.Name == "failure" && value.IsFailure)) return Fails(node, Code.InvalidLiteral);
            return value;
        }

        // The error of a form that constructs nothing, at its name: thrown, or noted where all are asked for.
        private GesValue Fails(GesDocumentNode node, string code, string? limitName = null, int limit = 0)
        {
            if (_errors is null) throw Error(lines!, code, node.Offset, limitName, limitName is null ? null : limit);
            _errors.Add(new GesDocumentDiagnostic(code, node.Offset, GesDocumentLines.TokenEnd(lines!.Text, node.Offset), limitName, limit));
            return GesValue.GesNothing();
        }

        private static GesValue List(GesValue[] items)
        {
            var list = new GesValue();
            list.SetList(items);
            return list;
        }

        // The keys of a Map with handle keys as values.
        private static GesValue[] Keys(GesDocumentNode node)
        {
            var keys = new GesValue[node.Labels.Length];
            for (var i = 0; i < keys.Length; i++)
                keys[i] = node.IsHandleKey(i) ? GesValue.GesHandle(GameEventScript.Api.GesHandle.Parse(node.Labels[i])) : GesValue.GesText(node.Labels[i]);
            return keys;
        }

        private GesValue[] Values(GesDocumentNode[] nodes)
        {
            var values = new GesValue[nodes.Length];
            for (var i = 0; i < values.Length; i++) values[i] = Value(nodes[i]);
            return values;
        }
    }
}
