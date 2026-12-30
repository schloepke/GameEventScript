// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>A decoded top-level value and the bytes it occupied.</summary>
public readonly struct GesSchemaDecoded
{
    internal GesSchemaDecoded(GesValue value, int byteCount)
    {
        Value = value;
        ByteCount = byteCount;
    }

    /// <summary>Gets the Record of a schema or the Message of a message or message set.</summary>
    public GesValue Value { get; }

    /// <summary>Gets the bytes the encoding occupied; further records may follow them.</summary>
    public int ByteCount { get; }
}

/// <summary>
/// The convenient path between GES values and the wire, for rare data. A Record or Map encodes by field name, and fields
/// without a schema entry, such as computed fields, are not transmitted. Only a Map that selects a union alternative must
/// have a field for each of its keys. Time-critical code uses
/// <see cref="GesSchemaWriter"/> and <see cref="GesSchemaReader"/>.
/// </summary>
public static class GesSchemaValues
{
    /// <summary>Returns a Text without the white space at both ends (specs/Semantics/Text.md#white-space); white space inside
    /// stays, and a Text of only white space becomes empty. A form calls it when it takes a value whose type is not
    /// untrimmed.</summary>
    /// <param name="text">The Text.</param>
    /// <returns>The trimmed Text, <paramref name="text"/> itself when there is nothing to trim.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static string TrimText(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        var start = 0;
        var end = text.Length;
        while (start < end && GesDataConstruction.IsWhitespace(text[start])) start++;
        while (end > start && GesDataConstruction.IsWhitespace(text[end - 1])) end--;
        return end - start == text.Length ? text : text.Substring(start, end - start);
    }

    /// <summary>Encodes a Record or Map through a schema, or a Message through a message.</summary>
    /// <param name="schema">The bound schema.</param>
    /// <param name="value">The value.</param>
    /// <param name="buffer">The buffer that receives the encoding.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="GesWireException">The value does not fit the schema.</exception>
    /// <exception cref="GesFatalRuntimeException">An external field getter of the value failed.</exception>
    public static int Encode(GesBoundSchema schema, GesValue value, Span<byte> buffer)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        var writer = new GesSchemaWriter(schema, buffer);
        if (schema.Kind == GesSchemaKind.Messages)
        {
            if (value.Message is not { } message) throw new GesWireException(GesWireException.TypeMismatch, "");
            if (schema.Nodes.Length > 0)
            {
                // The envelope of a set with parameters: the parameters, then the carried message.
                if (message.Name != schema.Name || message.Arguments.Count != schema.Labels.Length + 1) throw new GesWireException(GesWireException.TypeMismatch, "");
                // The envelope carries no tags of its own; the carried message keeps its tags.
                if (message.Tags.Count > 0) throw new GesWireException(GesWireException.UnknownTag, "");
                var argument = 0;
                for (var index = 0; index < schema.Nodes.Length; index = schema.Nodes[index].Next, argument++)
                {
                    if (message.Arguments.NameAt(argument) != schema.Labels[argument]) throw new GesWireException(GesWireException.TypeMismatch, schema.Nodes[index].Path);
                    EncodeNode(ref writer, schema, index, message.Arguments.ValueAt(argument), false);
                }

                var carried = message.Arguments.ValueAt(argument);
                if (message.Arguments.NameAt(argument) != MessageLabel || carried.Message is not { } inner) throw new GesWireException(GesWireException.TypeMismatch, MessageLabel);
                // Errors of the carried message name it as the argument message, as the lenient read does.
                try
                {
                    EncodeMember(ref writer, schema, carried, inner);
                }
                catch (GesWireException exception)
                {
                    throw new GesWireException(exception.Code, exception.Path.Length > 0 ? MessageLabel + "." + exception.Path : MessageLabel, exception.Detail);
                }

                return writer.Finish();
            }

            EncodeMember(ref writer, schema, value, message);
            return writer.Finish();
        }

        if (schema.Kind == GesSchemaKind.Message) EncodeMessage(ref writer, schema, value);
        else
        {
            if (value.CustomTypeName is { } name && name != schema.Name) throw new GesWireException(GesWireException.TypeMismatch, "");
            var fields = value.MaterializedMap() ?? throw new GesWireException(GesWireException.TypeMismatch, "");
            RefuseAdded(schema, schema.Name, "", fields);
            EncodeFields(ref writer, schema, 0, schema.Nodes.Length, fields, false);
        }

        return writer.Finish();
    }

    // Selects the member of a set that a message names and encodes the message.
    private static void EncodeMember(ref GesSchemaWriter writer, GesBoundSchema schema, GesValue value, GameEventScriptMessage message)
    {
        var member = Array.FindIndex(schema.Members, candidate => candidate.Name == message.Name);
        if (member < 0) throw new GesWireException(GesWireException.TypeMismatch, "");
        writer.SelectMember(member);
        EncodeMessage(ref writer, schema.Members[member], value);
    }

    /// <summary>Encodes a Record or Map as a delta against a baseline value of the same schema.</summary>
    /// <param name="schema">The bound schema.</param>
    /// <param name="value">The value.</param>
    /// <param name="baseline">The value that the receiver holds.</param>
    /// <param name="buffer">The buffer that receives the delta; <see cref="GesBoundSchema.MaxByteCount"/> always suffices.
    /// Encoding also uses it as scratch space, so a smaller buffer can fail with <c>wire.bufferTooSmall</c> even when the delta would fit.</param>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="GesWireException">A value does not fit the schema, or their keys differ.</exception>
    /// <exception cref="GesFatalRuntimeException">An external field getter of a value failed.</exception>
    public static int Encode(GesBoundSchema schema, GesValue value, GesValue baseline, Span<byte> buffer)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        // This path is for rare data, so it allocates its scratch space: a pool would put shared, synchronized state into the
        // Runtime. Time-critical code passes its own buffers to GesSchemaDelta. One scratch of the largest encoding serves
        // both records; only the bytes of the first one are kept, since a count pass would run external getters twice.
        var scratch = new byte[schema.MaxByteCount];
        var record = scratch.AsSpan(0, Encode(schema, value, scratch)).ToArray();
        var previousLength = Encode(schema, baseline, scratch);
        return GesSchemaDelta.Encode(schema, record, scratch.AsSpan(0, previousLength), buffer);
    }

    /// <summary>Decodes a delta against the baseline value it was encoded with.</summary>
    /// <param name="schema">The bound schema.</param>
    /// <param name="data">The delta; it may continue after it.</param>
    /// <param name="baseline">The value that this side holds.</param>
    /// <param name="byteLimit">An optional limit on the bytes of this delta.</param>
    /// <returns>The value and the bytes the delta occupied.</returns>
    /// <exception cref="GesWireException">The data is not a valid delta for this baseline.</exception>
    /// <exception cref="GesFatalRuntimeException">An external field getter of the baseline failed.</exception>
    public static GesSchemaDecoded Decode(GesBoundSchema schema, ReadOnlySpan<byte> data, GesValue baseline, long byteLimit = long.MaxValue)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        // One scratch of the largest encoding holds the baseline and then the decoded record, as in Encode.
        var scratch = new byte[schema.MaxByteCount];
        var previous = scratch.AsSpan(0, Encode(schema, baseline, scratch)).ToArray();
        var decoded = GesSchemaDelta.Decode(schema, data, previous, scratch, byteLimit);
        return new GesSchemaDecoded(Decode(schema, scratch.AsSpan(0, decoded.ByteCount)).Value, decoded.DeltaByteCount);
    }

    /// <summary>Decodes a Record or Message.</summary>
    /// <param name="schema">The bound schema.</param>
    /// <param name="data">The data; it may continue after the record.</param>
    /// <param name="byteLimit">An optional limit on the bytes of this record.</param>
    /// <returns>The value and the bytes it occupied.</returns>
    /// <exception cref="GesWireException">The data is not a valid encoding.</exception>
    public static GesSchemaDecoded Decode(GesBoundSchema schema, ReadOnlySpan<byte> data, long byteLimit = long.MaxValue) => Decode(schema, data, byteLimit, false);

    // With handle views each handle names the projection its field declares, which a decoded value otherwise leaves to its type.
    internal static GesSchemaDecoded Decode(GesBoundSchema schema, ReadOnlySpan<byte> data, long byteLimit, bool handleViews)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        var reader = new GesSchemaReader(schema, data, byteLimit) { HandleViews = handleViews };
        var current = schema;
        List<GesMessageArgument>? envelope = null;
        if (schema.Kind == GesSchemaKind.Messages)
        {
            if (schema.Nodes.Length > 0)
            {
                envelope = new List<GesMessageArgument>(schema.Labels.Length + 1);
                for (var index = 0; index < schema.Nodes.Length; index = schema.Nodes[index].Next)
                    envelope.Add(new GesMessageArgument(schema.Labels[envelope.Count], DecodeNode(ref reader, schema, index)));
            }

            current = schema.Members[reader.ReadMember()];
        }

        var value = current.Kind == GesSchemaKind.Message ? DecodeMessage(ref reader, current) : DecodeRecord(ref reader, current, current.Name, 0, current.Nodes.Length);
        if (envelope is not null)
        {
            envelope.Add(new GesMessageArgument(MessageLabel, value));
            value = GesValue.GesMessage(GameEventScriptMessage.Create(schema.Name, envelope, []));
        }

        return new GesSchemaDecoded(value, reader.Finish());
    }

    /// <summary>Reads the key of an encoded record without decoding the rest.</summary>
    /// <param name="schema">The bound schema, which has a key.</param>
    /// <param name="data">The data.</param>
    /// <returns>The key as an Int64, or the tag index of a Tag key with a set.</returns>
    /// <exception cref="GesWireException"><c>wire.typeMismatch</c> for a Text key or a Tag key without a set, which is read
    /// like its field with <see cref="GesSchemaReader.ReadText(GesSchemaField, Span{byte})"/>.</exception>
    public static long ReadKey(GesBoundSchema schema, ReadOnlySpan<byte> data) => new GesSchemaReader(schema, data).ReadKey();

    /// <summary>
    /// Completes a Message whose arguments are a subsequence of the declared labels in declared order: a missing argument
    /// takes its default, or Nothing when it is optional. The result has every declared argument and encodes strictly. This
    /// lenient read belongs to in-process receivers and to the typing step before encoding, never to a decoder; it checks
    /// labels only. Encoding the result checks kinds and ranges, reading it into a generated model only kinds;
    /// <see cref="CheckMessage"/> checks both and lists every issue.
    /// </summary>
    /// <param name="schema">The bound message or message set; a set selects its member by the message name.</param>
    /// <param name="message">The message.</param>
    /// <returns>The completed message with the same name and tags, or the message itself when nothing is missing.</returns>
    /// <exception cref="GesWireException">
    /// <c>wire.missingField</c> with the argument path when an argument without default is missing and not optional;
    /// <c>wire.typeMismatch</c> when the name is not a message of the schema or a label is unknown, repeated or out of order.
    /// </exception>
    public static GameEventScriptMessage CompleteMessage(GesBoundSchema schema, GameEventScriptMessage message)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        if (message is null) throw new ArgumentNullException(nameof(message));
        return Complete(schema.Schema.Declaration, message);
    }

    /// <summary>
    /// Completes a Message like <see cref="CompleteMessage(GesBoundSchema, GameEventScriptMessage)"/> without binding the
    /// schema, since the lenient read depends on no parameter value. It also completes messages whose arguments hold free
    /// data, such as a <c>:Map</c>, which have no wire form; generated models use it.
    /// </summary>
    /// <param name="schema">The message or message set; a set selects its member by the message name.</param>
    /// <param name="message">The message.</param>
    /// <returns>The completed message with the same name and tags, or the message itself when nothing is missing.</returns>
    /// <exception cref="GesWireException">
    /// <c>wire.missingField</c> with the argument path when an argument without default is missing and not optional;
    /// <c>wire.typeMismatch</c> when the name is not a message of the schema or a label is unknown, repeated or out of order.
    /// </exception>
    public static GameEventScriptMessage CompleteMessage(GesSchema schema, GameEventScriptMessage message)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        if (message is null) throw new ArgumentNullException(nameof(message));
        return Complete(schema.Declaration, message);
    }

    /// <summary>
    /// Checks a Message as it was sent against its declaration and lists everything that does not fit, without encoding it
    /// (specs/Schemas.md#message-check). It takes left-out arguments as the lenient read does, checks kinds, units, ranges, lengths and
    /// tags at every depth, and also takes messages whose arguments have no wire form. A host that hands a message to a generated model
    /// calls it first, since a model checks no ranges.
    /// </summary>
    /// <param name="schema">The message or message set; a set selects its member by the message name.</param>
    /// <param name="message">The message.</param>
    /// <param name="parameters">Parameter values; a bound whose parameter has no value is not checked.</param>
    /// <returns>The issues, those of the declared arguments in declared order, then the labels that fit nowhere in message order; empty when
    /// the message fits. At most 100 are listed, so a list of 100 may be cut off.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schema"/> or <paramref name="message"/> is null.</exception>
    /// <exception cref="ArgumentException">The schema is neither a message nor a message set.</exception>
    /// <exception cref="GesSchemaException"><c>schema.unitMismatch</c> when a parameter value has another kind or unit than its parameter.</exception>
    /// <exception cref="GesFatalRuntimeException">An external field getter of a value failed.</exception>
    public static IReadOnlyList<GesSchemaIssue> CheckMessage(GesSchema schema, GameEventScriptMessage message, GesSchemaParameters? parameters = null)
    {
        if (schema is null) throw new ArgumentNullException(nameof(schema));
        if (message is null) throw new ArgumentNullException(nameof(message));
        if (schema.Kind == GesSchemaKind.Schema) throw new ArgumentException($"'{schema.Name}' is neither a message nor a message set.", nameof(schema));
        if (parameters is not null) GesSchemaBinder.CheckParameters(schema, parameters);
        return GesSchemaMessageCheck.Check(schema.Declaration, message, parameters);
    }

    private static GameEventScriptMessage Complete(GesResolvedDeclaration schema, GameEventScriptMessage message)
    {
        if (schema.Kind == GesSchemaKind.Messages && schema.Fields.Length > 0)
        {
            // The envelope of a set with parameters: its own arguments, then the carried message, completed in turn.
            if (message.Name != schema.Name) throw new GesWireException(GesWireException.TypeMismatch, "");
            var arguments = new List<GesMessageArgument>(message.Arguments);
            var last = arguments.Count - 1;
            if (last < 0 || arguments[last].Name != MessageLabel)
            {
                if (arguments.Exists(candidate => candidate.Name == MessageLabel)) throw new GesWireException(GesWireException.TypeMismatch, MessageLabel);
                throw new GesWireException(GesWireException.MissingField, MessageLabel);
            }

            if (arguments[last].Value.Message is not { } carried) throw new GesWireException(GesWireException.TypeMismatch, MessageLabel);
            GameEventScriptMessage inner;
            try
            {
                inner = Complete(schema.Members.Length > 0 ? MemberOf(schema, carried) : schema, carried);
            }
            catch (GesWireException exception)
            {
                throw new GesWireException(exception.Code, exception.Path.Length > 0 ? MessageLabel + "." + exception.Path : MessageLabel, exception.Detail);
            }

            arguments.RemoveAt(last);
            var own = Complete(schema, arguments);
            if (own is null && ReferenceEquals(inner, carried)) return message;
            own ??= arguments;
            own.Add(new GesMessageArgument(MessageLabel, GesValue.GesMessage(inner)));
            return GameEventScriptMessage.Create(message.Name, own, message.Tags);
        }

        var current = schema.Kind == GesSchemaKind.Messages ? MemberOf(schema, message) : schema;
        if (current.Kind != GesSchemaKind.Message || message.Name != current.Name) throw new GesWireException(GesWireException.TypeMismatch, "");
        var completed = Complete(current, new List<GesMessageArgument>(message.Arguments));
        return completed is null ? message : GameEventScriptMessage.Create(message.Name, completed, message.Tags);
    }

    // The label of the argument that carries the message of a set with parameters.
    internal const string MessageLabel = "message";

    private static GesResolvedDeclaration MemberOf(GesResolvedDeclaration set, GameEventScriptMessage message)
    {
        var member = Array.FindIndex(set.Members, candidate => candidate.Name == message.Name);
        return member < 0 ? throw new GesWireException(GesWireException.TypeMismatch, "") : set.Members[member];
    }

    // The label of an argument; an unlabeled one has the label _.
    internal static string Label(GesResolvedField field) => field.Unlabeled ? "_" : field.Name;

    // What a declared argument gets from the given ones: the next of them, its default, nothing because it is optional, or a fault.
    private enum Filling : byte
    {
        Given,
        Default,
        Nothing,
        Missing,
        Unknown
    }

    // The label rule of the lenient read for one declared argument; `next` is the label of the next given one, null after the last.
    // An unknown label names its own argument (the message itself), as a label left over at the end does.
    private static Filling Fill(GesResolvedDeclaration current, int argument, string? next)
    {
        var field = current.Fields[argument];
        if (next is not null && next == Label(field)) return Filling.Given;
        if (field.Default is not null) return Filling.Default;
        if (field.Marker == GesSchemaFieldMarker.Optional) return Filling.Nothing;
        return next is not null && !Declared(current, argument, next) ? Filling.Unknown : Filling.Missing;
    }

    /// <summary>Whether <see cref="CompleteMessage(GesSchema, GameEventScriptMessage)"/> finds no fault with these labels. The message
    /// that the envelope of a set with parameters carries is not judged.</summary>
    internal static bool CompletesLabels(GesSchema schema, IReadOnlyList<string> labels)
    {
        var declaration = schema.Declaration;
        var count = labels.Count;
        if (declaration.Kind == GesSchemaKind.Messages)
        {
            if (count == 0 || labels[count - 1] != MessageLabel) return false;
            count--;
        }

        var position = 0;
        for (var argument = 0; argument < declaration.Fields.Length; argument++)
        {
            var filling = Fill(declaration, argument, position < count ? labels[position] : null);
            if (filling is Filling.Missing or Filling.Unknown) return false;
            if (filling == Filling.Given) position++;
        }

        return position == count;
    }

    // The arguments with every declared label, or null when none is missing.
    private static List<GesMessageArgument>? Complete(GesResolvedDeclaration current, List<GesMessageArgument> given)
    {
        var fields = current.Fields;
        var completed = new List<GesMessageArgument>(fields.Length);
        var position = 0;
        for (var argument = 0; argument < fields.Length; argument++)
        {
            var field = fields[argument];
            switch (Fill(current, argument, position < given.Count ? given[position].Name : null))
            {
                case Filling.Given: completed.Add(given[position++]); break;
                case Filling.Default: completed.Add(new GesMessageArgument(Label(field), Literal(field, field.Default!))); break;
                case Filling.Nothing: completed.Add(new GesMessageArgument(Label(field), GesValue.GesNothing())); break;
                case Filling.Unknown: throw new GesWireException(GesWireException.TypeMismatch, ArgumentPath(current, given[position].Name));
                default: throw new GesWireException(GesWireException.MissingField, field.Name);
            }
        }

        if (position < given.Count) throw new GesWireException(GesWireException.TypeMismatch, ArgumentPath(current, given[position].Name));
        return given.Count == completed.Count ? null : completed;
    }

    // The value of an argument's literal default; the kind, unit and integer form come from its only type, as when it binds,
    // and an empty default is the empty Map of a Map and the empty List otherwise.
    internal static GesValue Literal(GesResolvedField field, GesResolvedDefault fallback)
    {
        if (field.Alternatives.Length != 1) return Literal(fallback, false, false, default);
        var type = field.Alternatives[0];
        if (type.Exact) return Filled([], type.Max!.Value, TypeLiteral(type.Element![0], fallback));
        return TypeLiteral(type, fallback);
    }

    private static GesValue TypeLiteral(GesResolvedType type, GesResolvedDefault fallback)
    {
        if (fallback.Kind == GesSchemaDefaultKind.Empty) return type.Kind == GesSchemaTypeKind.Map ? GesValue.GesMap([], []) : GesValue.GesList([]);
        var number = type.Kind is GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity;
        return Literal(fallback, number && type.Constraints.Integer && type.Constraints.Step is null, type.Kind == GesSchemaTypeKind.Percentage, type.Unit);
    }

    // Whether a label is declared at or after an argument, so that a missing argument rather than a wrong label stops a read.
    private static bool Declared(GesResolvedDeclaration schema, int from, string label)
    {
        for (var index = from; index < schema.Fields.Length; index++)
            if (Label(schema.Fields[index]) == label) return true;
        return false;
    }

    // The path of the argument a label names, or the empty path of the message for a label it does not declare.
    private static string ArgumentPath(GesResolvedDeclaration schema, string label)
    {
        foreach (var field in schema.Fields)
            if (Label(field) == label) return field.Name;
        return "";
    }

    private static void EncodeMessage(ref GesSchemaWriter writer, GesBoundSchema schema, GesValue value)
    {
        if (value.Message is not { } message || message.Name != schema.Name) throw new GesWireException(GesWireException.TypeMismatch, "");
        var argument = 0;
        var nodes = schema.Nodes;
        foreach (var tag in message.Tags)
            if (!Array.Exists(nodes, node => node.IsTagBit && node.Name == tag)) throw new GesWireException(GesWireException.UnknownTag, "");

        var arguments = new List<GesMessageArgument>(message.Arguments);
        for (var index = 0; index < nodes.Length; index = nodes[index].Next)
        {
            if (nodes[index].IsTagBit)
            {
                writer.WriteBoolean(new GesSchemaField(schema, index), Contains(message.Tags, nodes[index].Name));
                continue;
            }

            if (argument >= arguments.Count) throw new GesWireException(GesWireException.MissingField, nodes[index].Path);
            var current = arguments[argument];
            if (current.Name != schema.Labels[argument]) throw new GesWireException(GesWireException.TypeMismatch, nodes[index].Path);
            argument++;
            EncodeNode(ref writer, schema, index, current.Value, false);
        }

        if (argument != arguments.Count) throw new GesWireException(GesWireException.TypeMismatch, "");
    }

    private static bool Contains(IReadOnlyList<string> tags, string tag)
    {
        foreach (var candidate in tags)
            if (candidate == tag) return true;
        return false;
    }

    private static GesValue DecodeMessage(ref GesSchemaReader reader, GesBoundSchema schema)
    {
        var nodes = schema.Nodes;
        var arguments = new List<GesMessageArgument>();
        var tags = new List<string>();
        for (var index = 0; index < nodes.Length; index = nodes[index].Next)
        {
            if (nodes[index].IsTagBit)
            {
                if (reader.ReadBoolean(new GesSchemaField(schema, index))) tags.Add(nodes[index].Name);
                continue;
            }

            arguments.Add(new GesMessageArgument(schema.Labels[arguments.Count], DecodeNode(ref reader, schema, index)));
        }

        return GesValue.GesMessage(GameEventScriptMessage.Create(schema.Name, arguments, tags));
    }

    private static void EncodeFields(ref GesSchemaWriter writer, GesBoundSchema schema, int start, int end, GesValueMap fields, bool strict)
    {
        for (var index = start; index < end; index = schema.Nodes[index].Next)
        {
            var last = Held(schema, start, end, fields, index, out var value);
            if (last >= 0 && !AcceptsNothing(schema, last)) throw new GesWireException(GesWireException.MissingField, schema.Nodes[last].Path);
            EncodeNode(ref writer, schema, index, value, strict);
        }
    }

    // The value of a field, or else of its default: a literal, or the value of the sibling it names, whose own default
    // applies in turn. Returns -1, or the field at the end of the chain that has no value, which reads as nothing.
    private static int Held(GesBoundSchema schema, int start, int end, GesValueMap fields, int index, out GesValue value)
    {
        ref readonly var node = ref schema.Nodes[index];
        for (var key = 0; key < fields.Length; key++)
            if (fields.KeyAt(key) == node.Name)
            {
                value = fields.ValueAt(key);
                return -1;
            }

        value = default;
        switch (node.Default)
        {
            case null:
                return index;
            case { Kind: GesSchemaDefaultKind.Field } fallback:
                for (var sibling = start; sibling < end; sibling = schema.Nodes[sibling].Next)
                    if (schema.Nodes[sibling].Name == fallback.Name) return Held(schema, start, end, fields, sibling, out value);
                return index;
            case var fallback when node.Fixed && node.Kind == GesSchemaNodeKind.List:
                value = Filled([], node.MaxCount, FillElement(schema, index, fallback));
                return -1;
            case var fallback:
                value = Literal(fallback, node.Kind == GesSchemaNodeKind.Integer, node.ValueKind == GesSchemaTypeKind.Percentage, node.Unit);
                return -1;
        }
    }

    // The value of a literal default that names no sibling: a Boolean, a tag, a text, the Map of a record literal, the empty
    // List, or a number of the field's kind and unit.
    internal static GesValue Literal(GesResolvedDefault fallback, bool integer, bool percentage, GesQuantityUnit unit)
    {
        switch (fallback.Kind)
        {
            case GesSchemaDefaultKind.Boolean:
                return GesValue.GesBoolean(fallback.Boolean);
            case GesSchemaDefaultKind.Tag:
                return GesValue.GesTag(fallback.Name);
            case GesSchemaDefaultKind.Text when fallback.Temporal is { } temporal:
                return TemporalValue(temporal, fallback.Name);
            case GesSchemaDefaultKind.Text:
                return GesValue.GesText(fallback.Name);
            case GesSchemaDefaultKind.Record:
                return fallback.Record!.Value;
            case GesSchemaDefaultKind.Empty:
                // Only a List binds, so an empty default that a bound schema holds is the empty List.
                return GesValue.GesList([]);
            case var _ when integer:
                var whole = fallback.Value.Significand;
                for (var power = 0; power < fallback.Value.Exponent; power++) whole *= 10;
                return GesValue.GesInteger(whole, unit);
            default:
                var number = double.Parse(fallback.Value.Canonical, System.Globalization.CultureInfo.InvariantCulture);
                return percentage ? GesValue.GesPercentage(number) : GesValue.GesFloat(number, unit);
        }
    }

    // A flag Map sets a member for true and leaves it unset for false or an absent key. Returns the wire code that
    // rejects the value, or null; a union alternative holds exactly the Maps that encoding accepts.
    internal static string? FlagMask(string[] members, GesValue value, out ulong mask)
    {
        mask = 0;
        if (value.ValueKind != GesBytecodeTypeKind.Map || value.CustomTypeName is not null || value.MaterializedMap() is not { } map)
            return GesWireException.TypeMismatch;
        for (var entry = 0; entry < map.Length; entry++)
        {
            var member = Array.IndexOf(members, map.KeyAt(entry));
            if (member < 0) return GesWireException.UnknownTag;
            var set = map.ValueAt(entry);
            if (set.ValueKind != GesBytecodeTypeKind.Boolean) return GesWireException.TypeMismatch;
            if (set.AsBoolean()) mask |= 1UL << member;
        }

        return null;
    }

    // The Map of the set members, each true.
    private static GesValue FlagMap(string[] members, ulong mask)
    {
        var keys = new List<string>();
        for (var member = 0; member < members.Length; member++)
            if ((mask >> member & 1) == 1) keys.Add(members[member]);
        var values = new GesValue[keys.Count];
        for (var index = 0; index < values.Length; index++) values[index] = GesValue.GesBoolean(true);
        return GesValue.GesMap(keys.ToArray(), values);
    }

    private static bool AcceptsNothing(GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        if (node.Optional) return true;
        if (node.Kind != GesSchemaNodeKind.Union) return false;
        for (var alternative = index + 1; alternative < node.Next; alternative = schema.Nodes[alternative].Next)
            if (schema.Nodes[alternative].Kind == GesSchemaNodeKind.Nothing) return true;
        return false;
    }

    // Strict encoding is the trial of a Map against a union alternative: a key without a field means that the alternative does not hold.
    private static void EncodeNode(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value, bool strict)
    {
        ref readonly var node = ref schema.Nodes[index];
        var field = new GesSchemaField(schema, index);
        if (value.IsNothing && (node.Optional || node.Kind != GesSchemaNodeKind.Union) && !(value.IsFailure && FailureNode(schema, index) >= 0))
        {
            if (!node.Optional) throw new GesWireException(GesWireException.NothingValue, node.Path);
            writer.WriteAbsent(field);
            return;
        }

        switch (node.Kind)
        {
            case GesSchemaNodeKind.Boolean:
                if (value.ValueKind != GesBytecodeTypeKind.Boolean) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                writer.WriteBoolean(field, value.AsBoolean());
                break;
            case GesSchemaNodeKind.Tag:
                if (value.ValueKind != GesBytecodeTypeKind.Tag) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                var tag = Array.IndexOf(node.Tags!, value.AsText());
                if (tag < 0) throw new GesWireException(GesWireException.UnknownTag, node.Path);
                writer.WriteTag(field, tag);
                break;
            case GesSchemaNodeKind.Flags:
                if (FlagMask(node.Tags!, value, out var mask) is { } rejected) throw new GesWireException(rejected, node.Path);
                writer.WriteFlags(field, mask);
                break;
            case GesSchemaNodeKind.Text when node.IsBytes:
                if (value.ValueKind != GesBytecodeTypeKind.Bytes) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                writer.WriteBytes(field, value.AsBytes());
                break;
            case GesSchemaNodeKind.Text:
                if (value.ValueKind != (node.IsTagText ? GesBytecodeTypeKind.Tag : GesBytecodeTypeKind.Text)) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                writer.WriteTextValue(field, value.AsText());
                break;
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Dice:
                if (value.ValueKind != GesBytecodeTypeKind.Dice) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                var rolls = value.AsDice();
                writer.BeginList(field, rolls.Length);
                foreach (var roll in rolls) writer.WriteInteger(new GesSchemaField(schema, index + 1), roll);
                break;
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Poly:
                var poly = GesPoly.FromValue(value, node.Unit) ?? throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                writer.BeginList(field, poly.Points.Count);
                foreach (var point in poly.Points) EncodePoint(ref writer, schema, index + 1, point.X, point.Y, point.Z);
                break;
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Map:
                EncodeHandleMap(ref writer, schema, index, value, strict);
                break;
            case GesSchemaNodeKind.List:
                if (value.ValueKind != GesBytecodeTypeKind.List) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                var items = value.AsList();
                if (node.Fixed && items.Length < node.MaxCount && node.Default is { Kind: not GesSchemaDefaultKind.Field } fill)
                {
                    var given = new GesValue[items.Length];
                    for (var item = 0; item < given.Length; item++) given[item] = items[item];
                    items = Filled(given, node.MaxCount, FillElement(schema, index, fill)).AsList();
                }
                writer.BeginList(field, items.Length);
                for (var item = 0; item < items.Length; item++) EncodeNode(ref writer, schema, index + 1, items[item], strict);
                break;
            case GesSchemaNodeKind.Group:
                EncodeGroup(ref writer, schema, index, value, strict);
                break;
            case GesSchemaNodeKind.Union:
                EncodeUnion(ref writer, schema, index, value, strict);
                break;
            case GesSchemaNodeKind.Integer when GesSchemaTypeNames.IsTemporal(node.ValueKind):
                // The count of a date and time value, an integer with the field's range.
                if (value.ValueKind != BytecodeKind(node.ValueKind)) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
                writer.WriteInteger(field, value.IntegerValue);
                break;
            default:
                EncodeNumber(ref writer, field, in node, value);
                break;
        }
    }

    // The kind and type name of a value select one alternative. Only a Map can fit several schemas, and the first that holds decides.
    private static void EncodeUnion(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value, bool strict)
    {
        ref readonly var node = ref schema.Nodes[index];
        var field = new GesSchemaField(schema, index);
        // A failure takes its own alternative; without one it is a nothing.
        if (value.IsFailure && FailureNode(schema, index) is >= 0 and var taken)
        {
            EncodeFailure(ref writer, schema, index, taken, value, strict);
            return;
        }

        var position = 0;
        GesWireException? failure = null;
        for (var alternative = index + 1; alternative < node.Next; alternative = schema.Nodes[alternative].Next, position++)
        {
            ref readonly var candidate = ref schema.Nodes[alternative];
            if (candidate.ValueKind == GesSchemaTypeKind.Reference && value.ValueKind == GesBytecodeTypeKind.Map && value.CustomTypeName is null)
            {
                var attempt = writer;
                try
                {
                    attempt.SelectAlternative(field, position);
                    EncodeNode(ref attempt, schema, alternative, value, true);
                    writer = attempt;
                    return;
                }
                catch (GesWireException exception) when (exception.Code != GesWireException.BufferTooSmall)
                {
                    // The next schema may hold; otherwise the last one reports why not.
                    failure = exception;
                }
            }
            else if (Selects(candidate.ValueKind, candidate.Unit, candidate.SchemaName, candidate.Tags, value))
            {
                writer.SelectAlternative(field, position);
                if (candidate.Kind != GesSchemaNodeKind.Nothing) EncodeNode(ref writer, schema, alternative, value, strict);
                return;
            }
        }

        throw failure ?? new GesWireException(value.IsNothing ? GesWireException.NothingValue : GesWireException.TypeMismatch, node.Path);
    }

    // The `:Failure` alternative of a union; -1 for another node or a union without one.
    private static int FailureNode(GesBoundSchema schema, int index)
    {
        if (schema.Nodes[index].Kind != GesSchemaNodeKind.Union) return -1;
        for (var alternative = index + 1; alternative < schema.Nodes[index].Next; alternative = schema.Nodes[alternative].Next)
            if (schema.Nodes[alternative].ValueKind == GesSchemaTypeKind.Failure) return alternative;
        return -1;
    }

    // The tag of the closed set, then the details, which only a type that names them takes.
    private static void EncodeFailure(ref GesSchemaWriter writer, GesBoundSchema schema, int union, int index, GesValue value, bool strict)
    {
        var position = 0;
        for (var alternative = union + 1; alternative != index; alternative = schema.Nodes[alternative].Next) position++;
        writer.SelectAlternative(new GesSchemaField(schema, union), position);
        ref readonly var node = ref schema.Nodes[index];
        var hasDetails = node.Kind == GesSchemaNodeKind.Group;
        var reasons = hasDetails ? index + 1 : index;
        var tag = Array.IndexOf(schema.Nodes[reasons].Tags!, value.FailureTag!);
        if (tag < 0) throw new GesWireException(GesWireException.UnknownTag, schema.Nodes[reasons].Path);
        if (hasDetails) writer.BeginNested(new GesSchemaField(schema, index));
        else if (!value.FailureDetails.IsNothing) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        writer.WriteTag(new GesSchemaField(schema, reasons), tag);
        if (hasDetails) EncodeNode(ref writer, schema, reasons + 1, value.FailureDetails, strict);
    }

    // Whether the kind, unit or type name of a value selects the alternative of a union, which encoding and the message check
    // (GesSchemaMessageCheck) both ask; a Map is tried against a schema instead.
    internal static bool Selects(GesSchemaTypeKind candidate, GesQuantityUnit unit, string name, string[]? tags, in GesValue value)
    {
        switch (candidate)
        {
            case GesSchemaTypeKind.Nothing: return value.IsNothing;
            case GesSchemaTypeKind.Failure: return false;
            case GesSchemaTypeKind.Boolean: return value.ValueKind == GesBytecodeTypeKind.Boolean;
            case GesSchemaTypeKind.Tag: return value.ValueKind == GesBytecodeTypeKind.Tag;
            case GesSchemaTypeKind.Text: return value.ValueKind == GesBytecodeTypeKind.Text;
            case GesSchemaTypeKind.Bytes: return value.ValueKind == GesBytecodeTypeKind.Bytes;
            case GesSchemaTypeKind.Flags: return FlagMask(tags!, value, out _) is null;
            case GesSchemaTypeKind.List: return value.ValueKind == GesBytecodeTypeKind.List;
            case GesSchemaTypeKind.Dice: return value.ValueKind == GesBytecodeTypeKind.Dice;
            case GesSchemaTypeKind.Point: return value.ValueKind == GesBytecodeTypeKind.Point;
            case GesSchemaTypeKind.Vector: return value.ValueKind == GesBytecodeTypeKind.Vector;
            case GesSchemaTypeKind.Box: return value.ExternalValue is GesGeometryLibrary.BoxValue;
            case GesSchemaTypeKind.Poly: return value.ExternalValue is GesGeometryLibrary.PolyValue;
            case GesSchemaTypeKind.Disc: return value.ExternalValue is GesGeometryLibrary.DiscValue;
            case GesSchemaTypeKind.Percentage: return value.ValueKind == GesBytecodeTypeKind.Percentage;
            case GesSchemaTypeKind.Reference: return value.CustomTypeName == name;
            case GesSchemaTypeKind.Handle: return value.Handle?.TypeName == name;
            case GesSchemaTypeKind.Map: return value.ValueKind == GesBytecodeTypeKind.Map && value.CustomTypeName is null && value.AsMap() is { TextKeyCount: 0 };
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal): return value.ValueKind == BytecodeKind(temporal);
            default: return value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && value.ValueUnit == unit;
        }
    }

    private static void EncodeGroup(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value, bool strict)
    {
        ref readonly var node = ref schema.Nodes[index];
        var field = new GesSchemaField(schema, index);
        if (node.ValueKind is GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector)
        {
            var kind = node.ValueKind == GesSchemaTypeKind.Point ? GesBytecodeTypeKind.Point : GesBytecodeTypeKind.Vector;
            if (value.ValueKind != kind || value.ValueUnit != node.Unit) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
            EncodePoint(ref writer, schema, index, value.X, value.Y, value.Z);
            return;
        }

        if (node.ValueKind == GesSchemaTypeKind.Box)
        {
            var box = GesBox.FromValue(value, node.Unit) ?? throw new GesWireException(GesWireException.TypeMismatch, node.Path);
            writer.BeginNested(field);
            EncodePoint(ref writer, schema, index + 1, box.Min.X, box.Min.Y, box.Min.Z);
            EncodePoint(ref writer, schema, schema.Nodes[index + 1].Next, box.Max.X, box.Max.Y, box.Max.Z);
            return;
        }

        if (node.ValueKind == GesSchemaTypeKind.Disc)
        {
            // The centre, then the radius, which a block can leave out: it is then zero, as an axis it leaves out is.
            var disc = GesDisc.FromValue(value, node.Unit) ?? throw new GesWireException(GesWireException.TypeMismatch, node.Path);
            writer.BeginNested(field);
            EncodePoint(ref writer, schema, index + 1, disc.Center.X, disc.Center.Y, disc.Center.Z);
            var radius = schema.Nodes[index + 1].Next;
            if (radius < node.Next) writer.WriteNumber(new GesSchemaField(schema, radius), disc.Radius);
            else if (disc.Radius != 0) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
            return;
        }

        if (node.ValueKind == GesSchemaTypeKind.Handle)
        {
            EncodeHandle(ref writer, schema, index, value);
            return;
        }

        if (node.ValueKind == GesSchemaTypeKind.Duration)
        {
            EncodeDuration(ref writer, schema, index, value);
            return;
        }

        if (value.CustomTypeName is { } name2 && name2 != node.SchemaName) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        var fields = value.MaterializedMap() ?? throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        if (strict && value.CustomTypeName is null && !HasEveryKey(schema, index, fields)) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        if (node.ValueKind == GesSchemaTypeKind.Reference) RefuseAdded(schema, node.SchemaName, node.Path, fields);
        writer.BeginNested(field);
        EncodeFields(ref writer, schema, index + 1, node.Next, fields, strict);
    }

    // A value of an open schema with a field it does not declare has no encoding, so that no added field is lost without notice
    // (specs/Schemas.md#added-fields).
    private static void RefuseAdded(GesBoundSchema schema, string name, string path, GesValueMap fields)
    {
        if (schema.Open is null || !schema.Open.TryGetValue(name, out var names)) return;
        for (var index = 0; index < fields.Length; index++)
        {
            var key = fields.KeyAt(index);
            if (!names.Contains(key) && (!fields.ValueAt(index).IsNothing || fields.ValueAt(index).IsFailure))
                throw new GesWireException(GesWireException.TypeMismatch, path.Length == 0 ? key : path + "." + key, "an added field has no encoding");
        }
    }

    // Whether a Record of the schema, as a model gives it, holds a field that its open schemas do not declare; with `unknown`, only one
    // that no block of the set adds either. Only the fields that lead to an open schema are read, so a lazy Record stays as it is.
    internal static bool HoldsAdded(GesResolvedDeclaration schema, in GesValue value, bool unknown = false)
    {
        if (!schema.ReachesOpen || value.ObjectValue is not GesCustomObject custom) return false;
        var lazy = custom.Lazy;
        if (lazy is null && schema.OpenNames is { } names)
        {
            var map = custom.Map;
            for (var index = 0; index < map.Length; index++)
            {
                var key = map.KeyAt(index);
                if (!names.Contains(key) && !(unknown && Array.Exists(schema.Fields, field => field.Name == key))) return true;
            }
        }

        foreach (var field in unknown ? schema.Fields : schema.Declared)
        {
            if (!Array.Exists(field.Alternatives, type => type.ReachesOpen)) continue;
            if (lazy is null)
            {
                if (custom.Map.Get(field.Name) is { } held && HoldsAdded(field.Alternatives, held, unknown)) return true;
            }
            else if (lazy.Shape.IndexOf(field.Name) is var index and >= 0 && HoldsAdded(field.Alternatives, lazy.ReadField(index), unknown)) return true;
        }

        return false;
    }

    private static bool HoldsAdded(GesResolvedType[] alternatives, in GesValue value, bool unknown)
    {
        foreach (var type in alternatives)
        {
            if (!type.ReachesOpen) continue;
            if (type.Details is { } details)
            {
                if (HoldsAdded(details, value.FailureDetails, unknown)) return true;
            }
            else if (type.Reference is { } reference)
            {
                if (value.CustomTypeName == reference.Name && HoldsAdded(reference, in value, unknown)) return true;
            }
            else if (type.Element is { } element)
            {
                if (value.ValueKind == GesBytecodeTypeKind.List)
                {
                    var items = value.AsList();
                    for (var index = 0; index < items.Length; index++)
                        if (HoldsAdded(element, items[index], unknown)) return true;
                }
                else if (value.CustomTypeName is null && value.AsMap() is { } entries)
                {
                    for (var index = 0; index < entries.Length; index++)
                        if (HoldsAdded(element, entries.ValueAt(index), unknown)) return true;
                }
            }
        }

        return false;
    }

    // A Duration sends the parts its form holds; a part it does not hold is zero, and an exact Duration's milliseconds lie in
    // the range of the field.
    private static void EncodeDuration(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value)
    {
        ref readonly var node = ref schema.Nodes[index];
        if (value.ValueKind != GesBytecodeTypeKind.Duration) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        long months = value.DurationMonths, days = value.DurationDays, milliseconds = value.IntegerValue;
        var held = 0;
        for (var child = index + 1; child < node.Next; child = schema.Nodes[child].Next) held |= 1 << Array.IndexOf(GesSchemaTemporal.PartNames, schema.Nodes[child].Name);
        if ((held & 1) == 0 && months != 0 || (held & 2) == 0 && days != 0 || (held & 4) == 0 && milliseconds != 0)
            throw new GesWireException(GesWireException.OutOfRange, node.Path);
        writer.BeginNested(new GesSchemaField(schema, index));
        for (var child = index + 1; child < node.Next; child = schema.Nodes[child].Next)
            writer.WriteInteger(new GesSchemaField(schema, child), Array.IndexOf(GesSchemaTemporal.PartNames, schema.Nodes[child].Name) switch { 0 => months, 1 => days, _ => milliseconds });
    }

    // The parts of a Duration in wire order; nonzero parts of different signs are no Duration.
    private static GesValue DecodeDuration(ref GesSchemaReader reader, GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        reader.BeginNested(new GesSchemaField(schema, index));
        long months = 0, days = 0, milliseconds = 0;
        for (var child = index + 1; child < node.Next; child = schema.Nodes[child].Next)
        {
            var part = reader.ReadInteger(new GesSchemaField(schema, child));
            switch (Array.IndexOf(GesSchemaTemporal.PartNames, schema.Nodes[child].Name))
            {
                case 0: months = part; break;
                case 1: days = part; break;
                default: milliseconds = part; break;
            }
        }

        if (GesSchemaTemporal.MixedSigns(months, days, milliseconds)) throw new GesWireException(GesWireException.OutOfRange, node.Path, "the parts of a Duration have one sign");
        return GesValue.DurationValue(months, days, milliseconds);
    }

    // The value kind of a date and time type.
    internal static GesBytecodeTypeKind BytecodeKind(GesSchemaTypeKind kind) => kind switch
    {
        GesSchemaTypeKind.Instant => GesBytecodeTypeKind.Instant,
        GesSchemaTypeKind.DateTime => GesBytecodeTypeKind.DateTime,
        GesSchemaTypeKind.Date => GesBytecodeTypeKind.Date,
        GesSchemaTypeKind.Time => GesBytecodeTypeKind.Time,
        GesSchemaTypeKind.YearWeek => GesBytecodeTypeKind.YearWeek,
        GesSchemaTypeKind.YearMonth => GesBytecodeTypeKind.YearMonth,
        _ => GesBytecodeTypeKind.Duration
    };

    // The value of a text in a form of the date and time type, or nothing.
    internal static GesValue TemporalValue(GesSchemaTypeKind kind, string text)
    {
        if (kind != GesSchemaTypeKind.Duration)
            return GesSchemaTemporal.Read(kind, text) is { } count ? GesValue.Temporal(BytecodeKind(kind), count) : default;
        return GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) ? GesValue.DurationValue(months, days, milliseconds) : default;
    }

    // A handle sends its identity: the id, the version of an `@Name~` field and the part of a type with a part; a version in an `@Name`
    // field is dropped.
    private static void EncodeHandle(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value)
    {
        ref readonly var node = ref schema.Nodes[index];
        if (value.Handle is not { } handle || handle.TypeName != node.SchemaName) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        if (!handle.Ref.IsNothing) throw new GesWireException(GesWireException.UnresolvedRef, node.Path);
        writer.BeginNested(new GesSchemaField(schema, index));
        var child = index + 1;
        EncodeNode(ref writer, schema, child, handle.Id, false);
        child = schema.Nodes[child].Next;
        if (child < node.Next && schema.Nodes[child].Name == "version")
        {
            if (!handle.HasVersion) throw new GesWireException(GesWireException.MissingVersion, schema.Nodes[child].Path);
            EncodeNode(ref writer, schema, child, handle.Version, false);
            child = schema.Nodes[child].Next;
        }

        if (child < node.Next) EncodeNode(ref writer, schema, child, handle.Part, false);
    }

    // A handle Map sends its entries in ascending key order, which is the canonical order of its handle keys.
    private static void EncodeHandleMap(ref GesSchemaWriter writer, GesBoundSchema schema, int index, GesValue value, bool strict)
    {
        ref readonly var node = ref schema.Nodes[index];
        if (value.CustomTypeName is not null || value.AsMap() is not { } map || map.TextKeyCount != 0) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        writer.BeginList(new GesSchemaField(schema, index), map.Length);
        var entry = new GesSchemaField(schema, index + 1);
        var key = index + 2;
        var element = schema.Nodes[key].Next;
        for (var position = 0; position < map.Length; position++)
        {
            writer.BeginNested(entry);
            EncodeNode(ref writer, schema, key, map.KeyValueAt(position), strict);
            EncodeNode(ref writer, schema, element, map.ValueAt(position), strict);
        }
    }

    private static GesValue DecodeHandle(ref GesSchemaReader reader, GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        reader.BeginNested(new GesSchemaField(schema, index));
        var child = index + 1;
        var id = DecodeNode(ref reader, schema, child);
        child = schema.Nodes[child].Next;
        var version = default(GesValue);
        if (child < node.Next && schema.Nodes[child].Name == "version")
        {
            version = DecodeNode(ref reader, schema, child);
            child = schema.Nodes[child].Next;
        }

        var part = child < node.Next ? DecodeNode(ref reader, schema, child) : default;
        var handle = GesHandle.FromWire(node.SchemaName, id, version, part, node.KeyedHandle);
        return GesValue.GesHandle(reader.HandleViews && node.HandleView is { } view ? handle.WithView(version, view) : handle);
    }

    private static GesValue DecodeHandleMap(ref GesSchemaReader reader, GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        var count = reader.BeginList(new GesSchemaField(schema, index));
        var entry = new GesSchemaField(schema, index + 1);
        var key = index + 2;
        var element = schema.Nodes[key].Next;
        var keys = new List<GesHandle>(Math.Min(count, 1024));
        var values = new List<GesValue>(Math.Min(count, 1024));
        for (var position = 0; position < count; position++)
        {
            reader.BeginNested(entry);
            var handle = DecodeHandle(ref reader, schema, key).Handle!;
            if (keys.Count > 0 && keys[^1].CompareTo(handle) >= 0) throw new GesWireException(GesWireException.InvalidKeyOrder, schema.Nodes[key].Path);
            keys.Add(handle);
            values.Add(DecodeNode(ref reader, schema, element));
        }

        return GesValue.GesMap(new GesValueMap([], keys.ToArray(), values.ToArray()));
    }

    // A checked document writes a Box as the Map of its corners, a Poly as the List of its points and a Disc as the Map of its
    // centre and radius, since documents have no geometry literal; this gives them the geometry library's values, as the
    // schema's fields and their alternatives expect. `chosen` holds the alternative that held for each union of several by the
    // exact path of its value, so that a value takes the alternative the check chose rather than the first one its shape fits;
    // a Map of a chosen schema alternative becomes a Record of that schema, which a model reads as that alternative.
    internal static GesValue DocumentShapes(GesResolvedDeclaration schema, GesValue value, IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen = null)
        => DocumentShapes(schema, value, "", chosen is { Count: 0 } ? null : chosen, value.CustomTypeName);

    private static GesValue DocumentShapes(GesResolvedDeclaration schema, GesValue value, string position, IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen, string? name)
    {
        if (value.AsMap() is not { } map) return value;
        var keys = new string[map.Length];
        var values = new GesValue[map.Length];
        for (var index = 0; index < map.Length; index++)
        {
            keys[index] = map.KeyAt(index);
            var entry = map.ValueAt(index);
            var field = Array.Find(schema.Fields, candidate => candidate.Name == keys[index]);
            // Positions only name the alternatives a check chose; without any, none is written.
            values[index] = field is null ? entry : DocumentShape(field.Alternatives, entry, chosen is null ? "" : GesSchemaDocumentCheck.Join(position, field.Name), chosen);
        }

        return name is not null ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);
    }

    internal static GesValue DocumentShape(GesResolvedType[] alternatives, GesValue value, string position, IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen)
    {
        GesResolvedType? held = null;
        var candidates = chosen is not null && chosen.TryGetValue((position, alternatives), out held) ? [held] : alternatives;
        foreach (var type in candidates)
        {
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Box when value.AsMap() is { Length: 2 } corners && corners.Get("lower") is { } lower && corners.Get("upper") is { } upper
                    && GesPoint.FromValue(lower, type.Unit) is { } low && GesPoint.FromValue(upper, type.Unit) is { } high:
                    return new GesBox(low, high).ToValue(type.Unit);
                case GesSchemaTypeKind.Poly when value.ValueKind == GesBytecodeTypeKind.List && Points(value.AsList(), type.Unit) is { } points:
                    return new GesPoly(points).ToValue(type.Unit);
                case GesSchemaTypeKind.Disc when value.AsMap() is { Length: 2 } parts && parts.Get("center") is { } center && parts.Get("radius") is { } radius
                    && GesPoint.FromValue(center, type.Unit) is { } middle && radius.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float && radius.ValueUnit == type.Unit:
                    return new GesDisc(middle, radius.AsNumber()).ToValue(type.Unit);
                case GesSchemaTypeKind.List when type.Element is { } element && value.ValueKind == GesBytecodeTypeKind.List:
                    var list = value.AsList();
                    var shaped = new GesValue[list.Length];
                    for (var index = 0; index < shaped.Length; index++) shaped[index] = DocumentShape(element, list[index], chosen is null ? "" : GesSchemaDocumentCheck.Element(position, index), chosen);
                    return GesValue.GesList(shaped);
                case GesSchemaTypeKind.Map when type.Handle is not null && type.Element is { } values && value.AsMap() is { } entries && value.CustomTypeName is null:
                {
                    var keys = new GesValue[entries.Length];
                    var shapedValues = new GesValue[entries.Length];
                    for (var index = 0; index < keys.Length; index++)
                    {
                        keys[index] = entries.KeyValueAt(index);
                        var entry = chosen is null ? "" : entries.HandleKey(index) is { } handle ? GesSchemaDocumentCheck.Entry(position, handle) : GesSchemaDocumentCheck.Element(position, index);
                        shapedValues[index] = DocumentShape(values, entries.ValueAt(index), chosen is null ? "" : GesSchemaDocumentCheck.Join(entry, "value"), chosen);
                    }

                    return GesValue.GesMapOfKeys(keys, shapedValues);
                }
                case GesSchemaTypeKind.Failure when type.Details is { } details && value.FailureDetails is { IsNothing: false } described:
                    return GesValue.Failure(value.FailureTag!, DocumentShape(details, described, chosen is null ? "" : GesSchemaDocumentCheck.Join(position, "details"), chosen));
                case GesSchemaTypeKind.Reference when value.AsMap() is not null && (value.CustomTypeName is not { } name || name == type.ReferenceName):
                    return DocumentShapes(type.Reference!, value, position, chosen, held is null ? value.CustomTypeName : type.ReferenceName);
                // A Text alternative before a date and time one keeps the text.
                case GesSchemaTypeKind.Text when value.ValueKind == GesBytecodeTypeKind.Text:
                    return value;
                // A date and time field reads its quoted ISO text (specs/Documents.md#type-directed-values).
                case var temporal when GesSchemaTypeNames.IsTemporal(temporal) && value.ValueKind == GesBytecodeTypeKind.Text && TemporalValue(temporal, value.AsText()) is { IsNothing: false } read:
                    return read;
            }
        }

        return value;
    }

    // The Points of a document Poly in the field's unit, or null when an item is no such Point.
    private static GesPoint[]? Points(GesValueSlice items, GesQuantityUnit unit)
    {
        var points = new GesPoint[items.Length];
        for (var index = 0; index < points.Length; index++)
        {
            if (GesPoint.FromValue(items[index], unit) is not { } point) return null;
            points[index] = point;
        }

        return points;
    }

    // The components of a Point, Vector, Box corner or Poly point; an axis that the block leaves out must be zero.
    private static void EncodePoint(ref GesSchemaWriter writer, GesBoundSchema schema, int index, double x, double y, double z)
    {
        ref readonly var node = ref schema.Nodes[index];
        var seenX = false;
        var seenY = false;
        var seenZ = false;
        writer.BeginNested(new GesSchemaField(schema, index));
        for (var axis = index + 1; axis < node.Next; axis++)
        {
            var name = schema.Nodes[axis].Name;
            seenX |= name == "x";
            seenY |= name == "y";
            seenZ |= name == "z";
            writer.WriteNumber(new GesSchemaField(schema, axis), name == "x" ? x : name == "y" ? y : z);
        }

        if ((!seenX && x != 0) || (!seenY && y != 0) || (!seenZ && z != 0)) throw new GesWireException(GesWireException.TypeMismatch, node.Path);
    }

    private static bool HasEveryKey(GesBoundSchema schema, int index, GesValueMap fields)
    {
        for (var key = 0; key < fields.Length; key++)
        {
            var found = false;
            for (var child = index + 1; child < schema.Nodes[index].Next && !found; child = schema.Nodes[child].Next) found = schema.Nodes[child].Name == fields.KeyAt(key);
            if (!found) return false;
        }

        return true;
    }

    private static void EncodeNumber(ref GesSchemaWriter writer, GesSchemaField field, in GesSchemaNode node, GesValue value)
    {
        // Boolean and Dice are numeric in the language, but a field takes them only after an explicit conversion.
        var percent = value.ValueKind == GesBytecodeTypeKind.Percentage;
        if (!(value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float || percent) || percent != (node.ValueKind == GesSchemaTypeKind.Percentage) || value.ValueUnit != node.Unit)
            throw new GesWireException(GesWireException.TypeMismatch, node.Path);
        if (value.ValueKind == GesBytecodeTypeKind.Integer) writer.WriteInteger(field, value.AsInteger());
        else writer.WriteNumber(field, value.AsNumeric);
    }

    private static GesValue DecodeRecord(ref GesSchemaReader reader, GesBoundSchema schema, string name, int start, int end)
    {
        var keys = new List<string>();
        var values = new List<GesValue>();
        for (var index = start; index < end; index = schema.Nodes[index].Next)
        {
            keys.Add(schema.Nodes[index].Name);
            values.Add(DecodeNode(ref reader, schema, index));
        }

        if (schema.Computed.TryGetValue(name, out var computed)) Derive(computed, keys, values);
        return GesValue.GesRecord(name, keys.ToArray(), values.ToArray());
    }

    // A decoded value without the computed fields its decoding added, at every depth: the stored state a resolver answers,
    // whose computed fields the host adds itself (specs/HostRuntime.md#handles).
    internal static GesValue StoredFields(GesBoundSchema schema, GesValue value) => schema.Computed.Count == 0 ? value : WithoutComputed(schema.Computed, value);

    // A value without the computed fields of the Records it holds, at every depth, by Record name; it applies no defaults and
    // checks nothing else. A value that holds no such field is returned as it is, without a copy.
    internal static GesValue WithoutComputed(IReadOnlyDictionary<string, GesResolvedComputed[]> computedFields, GesValue value)
    {
        if (value.ExternalValue is not null) return value;
        if (value.ValueKind == GesBytecodeTypeKind.List)
        {
            var items = value.AsList();
            GesValue[]? stored = null;
            for (var index = 0; index < items.Length; index++)
            {
                var item = WithoutComputed(computedFields, items[index]);
                if (stored is null && ReferenceEquals(item.ObjectValue, items[index].ObjectValue)) continue;
                if (stored is null)
                {
                    stored = new GesValue[items.Length];
                    for (var copied = 0; copied < index; copied++) stored[copied] = items[copied];
                }

                stored[index] = item;
            }

            return stored is null ? value : GesValue.GesList(stored);
        }

        if (value.FailureDetails is { IsNothing: false } details)
        {
            var kept = WithoutComputed(computedFields, details);
            return ReferenceEquals(kept.ObjectValue, details.ObjectValue) ? value : GesValue.Failure(value.FailureTag!, kept);
        }

        if (value.AsMap() is not { } map) return value;
        var name = value.CustomTypeName;
        var computed = name is null ? null : computedFields.GetValueOrDefault(name);
        List<GesValue>? values = null;
        List<string>? keys = null;
        GesValue[]? entryKeys = null;
        for (var index = 0; index < map.Length; index++)
        {
            var key = name is null ? null : map.KeyAt(index);
            var dropped = computed is not null && IsComputed(computed, key!);
            var entry = dropped ? default : WithoutComputed(computedFields, map.ValueAt(index));
            if (values is null && !dropped && ReferenceEquals(entry.ObjectValue, map.ValueAt(index).ObjectValue)) continue;
            if (values is null)
            {
                // The first change: the entries before it stay as they were.
                values = new List<GesValue>(map.Length);
                if (name is null) entryKeys = new GesValue[map.Length];
                else keys = new List<string>(map.Length);
                for (var copied = 0; copied < index; copied++)
                {
                    values.Add(map.ValueAt(copied));
                    if (entryKeys is not null) entryKeys[copied] = map.KeyValueAt(copied);
                    else keys!.Add(map.KeyAt(copied));
                }
            }

            if (dropped) continue;
            values.Add(entry);
            if (entryKeys is not null) entryKeys[index] = map.KeyValueAt(index);
            else keys!.Add(key!);
        }

        if (values is null) return value;
        return name is null ? GesValue.GesMapOfKeys(entryKeys!, values.ToArray()) : GesValue.GesRecord(name, keys!.ToArray(), values.ToArray());
    }

    // Whether a Record key names one of its computed fields; a loop, so that no closure is allocated per entry.
    private static bool IsComputed(GesResolvedComputed[] computed, string key)
    {
        for (var index = 0; index < computed.Length; index++)
            if (string.Equals(computed[index].Name, key, StringComparison.Ordinal)) return true;
        return false;
    }

    // Adds the computed fields in order, each reading the fields and the computed fields before it, as a script record does.
    private static void Derive(GesResolvedComputed[] computed, List<string> keys, List<GesValue> values)
    {
        var scope = new RecordScope(keys, values);
        foreach (var field in computed)
        {
            var value = ComputedValue(field, scope);
            keys.Add(field.Name);
            values.Add(value);
        }
    }

    // The value of a computed field from the fields of its Record in `scope`.
    internal static GesValue ComputedValue(GesResolvedComputed field, GesComputedScope scope) => Computed(field, GesComputedEvaluation.Evaluate(field.Expression, scope, null));

    // A stored value as a computed field reads it.
    internal static GesComputedValue ComputedOperand(GesValue value) => RecordScope.Convert(value);

    // A List element as the expression over it reads it.
    internal static GesComputedScope ElementScope(GesValue value) => RecordScope.Of(value);

    // The value of a computed field from the result of its expression, cast to the field's type.
    private static GesValue Computed(GesResolvedComputed field, GesComputedValue result)
    {
        var value = GesComputedMath.Cast(result, field.Type);
        return value.Kind switch
        {
            GesComputedKind.Integer => GesValue.GesInteger(value.Integer, field.Unit),
            GesComputedKind.Float => GesValue.GesFloat(value.Number, field.Unit),
            GesComputedKind.Percentage => GesValue.GesPercentage(value.Number),
            GesComputedKind.True or GesComputedKind.False => GesValue.GesBoolean(value.Kind == GesComputedKind.True),
            GesComputedKind.Vector => value.Vector.ToValue(field.Unit),
            GesComputedKind.Point => value.Point.ToValue(field.Unit),
            GesComputedKind.Box => ((GesBox)value.Shape!).ToValue(field.Unit),
            GesComputedKind.Disc => ((GesDisc)value.Shape!).ToValue(field.Unit),
            GesComputedKind.Poly => ((GesPoly)value.Shape!).ToValue(field.Unit),
            _ => default
        };
    }

    // The fields of a state Record as a filtered projection's rule or a visibility rule reads them, reusable from one Record
    // to the next so that a test allocates nothing: the Record's own fields are read in place, and its computed fields are
    // derived on first read, in order, each reading the fields and the computed fields before it, where the Record lacks
    // them, as a stored state does at every depth. A visibility rule also reads the entry's handle and the party values.
    internal sealed class StateScope : GesComputedScope
    {
        private GesValueMap? _fields;
        private GesResolvedDeclaration _schema = null!;
        private GesValue[] _derived = [];
        private int _derivedCount;
        private GesHandle? _entry;
        private GesValueMap? _party;

        // Prepares the scope for one Record; false when the value is no Record or Map.
        internal bool Reset(GesValue state, GesResolvedDeclaration schema, GesHandle? entry, GesValueMap? party)
        {
            _fields = state.MaterializedMap();
            _schema = schema;
            _derivedCount = 0;
            _entry = entry;
            _party = party;
            return _fields is not null;
        }

        // Drops the references of the last Record, so that a kept scope does not hold it.
        internal void Clear()
        {
            _fields = null;
            _entry = null;
            _party = null;
            Array.Clear(_derived, 0, _derivedCount);
            _derivedCount = 0;
        }

        internal override GesComputedValue Self() => _entry is { } entry ? GesComputedValue.OfHandle(entry) : GesComputedValue.Nothing;

        internal override GesComputedValue Party(string name)
        {
            if (_party is not { } values) return GesComputedValue.Nothing;
            for (var index = 0; index < values.Length; index++)
                if (string.Equals(values.KeyAt(index), name, StringComparison.Ordinal)) return RecordScope.Convert(values.ValueAt(index));
            return GesComputedValue.Nothing;
        }

        internal override GesComputedValue Read(string[] path, bool percentage) => RecordScope.Convert(Walk(path));

        internal override bool Has(string[] path) => Walk(path).Kind != GesBytecodeTypeKind.Nothing;

        internal override int Count(string[] path) => Walk(path).ObjectValue is GesValue[] items ? items.Length : 0;

        internal override GesComputedScope Element(string[] path, int index)
        {
            var element = ((GesValue[])Walk(path).ObjectValue!)[index];
            if (Schema(_schema, path, path.Length - 1) is { } holder && Stored(holder, path[^1])?.Alternatives is [{ Element: [{ Reference: { Computed.Length: > 0 } record }] }])
            {
                var scope = new StateScope();
                if (scope.Reset(element, record, null, null)) return scope;
            }

            return RecordScope.Of(element);
        }

        private GesValue Walk(string[] path)
        {
            var current = Field(path[0]);
            for (var segment = 1; segment < path.Length; segment++)
            {
                if (current.MaterializedMap() is not { } fields) return default;
                var found = -1;
                for (var key = 0; key < fields.Length; key++)
                    if (fields.KeyAt(key) == path[segment]) found = key;
                current = found >= 0 ? fields.ValueAt(found) : Lacking(current, path, segment);
            }

            return current;
        }

        // A field that a Record on a path lacks: nothing, or the value of a computed field.
        private GesValue Lacking(GesValue record, string[] path, int segment)
        {
            if (Schema(_schema, path, segment) is not { Computed.Length: > 0 } schema) return default;
            var scope = new StateScope();
            return scope.Reset(record, schema, null, null) ? scope.Field(path[segment]) : default;
        }

        // The schema of the Record that the first fields of a path lead to, from a schema; null where they lead to none.
        private static GesResolvedDeclaration? Schema(GesResolvedDeclaration schema, string[] path, int count)
        {
            var current = schema;
            for (var segment = 0; segment < count; segment++)
            {
                if (Stored(current, path[segment])?.Alternatives is not [{ Kind: GesSchemaTypeKind.Reference, Reference: { } next }]) return null;
                current = next;
            }

            return current;
        }

        private static GesResolvedField? Stored(GesResolvedDeclaration schema, string name)
        {
            foreach (var field in schema.Fields)
                if (string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
            return null;
        }

        // A field of the Record, or else one of its computed fields, derived with those before it on first read.
        private GesValue Field(string name)
        {
            var fields = _fields!;
            for (var index = 0; index < fields.Length; index++)
                if (string.Equals(fields.KeyAt(index), name, StringComparison.Ordinal)) return fields.ValueAt(index);
            var computed = _schema.Computed;
            for (var index = 0; index < computed.Length; index++)
            {
                if (!string.Equals(computed[index].Name, name, StringComparison.Ordinal)) continue;
                if (_derived.Length < computed.Length) _derived = new GesValue[computed.Length];
                while (_derivedCount <= index)
                {
                    var field = computed[_derivedCount];
                    // The field reads only those before it: the count rises after its value is known.
                    _derived[_derivedCount] = Computed(field, GesComputedEvaluation.Evaluate(field.Expression, this, null));
                    _derivedCount++;
                }

                return _derived[index];
            }

            return default;
        }
    }

    // The decoded fields of a record, or a value of a list element, as computed fields read them.
    private sealed class RecordScope : GesComputedScope
    {
        private readonly List<string>? _keys;
        private readonly List<GesValue>? _values;
        private readonly GesValue _value;

        internal RecordScope(List<string> keys, List<GesValue> values)
        {
            _keys = keys;
            _values = values;
        }

        private RecordScope(GesValue value) => _value = value;

        // The scope of a List element.
        internal static RecordScope Of(GesValue value) => new(value);

        internal override GesComputedValue Read(string[] path, bool percentage) => Convert(Walk(path));

        internal static GesComputedValue Convert(GesValue value)
        {
            return value.Kind switch
            {
                GesBytecodeTypeKind.Integer => GesComputedValue.OfInteger(value.IntegerValue),
                GesBytecodeTypeKind.Float => GesComputedValue.OfFloat(value.FloatValue),
                GesBytecodeTypeKind.Percentage => GesComputedValue.OfPercentage(value.FloatValue),
                GesBytecodeTypeKind.Boolean => GesComputedValue.OfBoolean(value.IsTrue),
                GesBytecodeTypeKind.Vector => GesComputedValue.OfVector(value.X, value.Y, value.Z),
                GesBytecodeTypeKind.Point => GesComputedValue.OfPoint(value.X, value.Y, value.Z),
                GesBytecodeTypeKind.Tag => GesComputedValue.OfTag(value.TextValue),
                GesBytecodeTypeKind.Handle when value.Handle is { } handle => GesComputedValue.OfHandle(handle),
                GesBytecodeTypeKind.Duration => GesComputedValue.OfDuration(value.DurationMonths, value.DurationDays, value.IntegerValue),
                >= GesBytecodeTypeKind.Instant and <= GesBytecodeTypeKind.YearMonth => GesComputedValue.OfTemporal(GesComputedKind.Instant + (value.Kind - GesBytecodeTypeKind.Instant), value.IntegerValue),
                _ => value.ExternalValue switch
                {
                    GesGeometryLibrary.BoxValue box => GesComputedValue.OfBox(box.Box),
                    GesGeometryLibrary.DiscValue disc => GesComputedValue.OfDisc(disc.Disc),
                    GesGeometryLibrary.PolyValue poly => GesComputedValue.OfPoly(poly.Poly),
                    _ => GesComputedValue.Nothing
                }
            };
        }

        internal override bool Has(string[] path) => Walk(path).Kind != GesBytecodeTypeKind.Nothing;

        internal override int Count(string[] path) => Walk(path).ObjectValue is GesValue[] items ? items.Length : 0;

        internal override GesComputedScope Element(string[] path, int index) => new RecordScope(((GesValue[])Walk(path).ObjectValue!)[index]);

        private GesValue Walk(string[] path)
        {
            var current = _value;
            for (var segment = 0; segment < path.Length; segment++)
            {
                if (segment == 0 && _keys is not null)
                {
                    var index = _keys.IndexOf(path[0]);
                    current = index >= 0 ? _values![index] : default;
                    continue;
                }

                if (current.MaterializedMap() is not { } fields) return default;
                var found = default(GesValue);
                for (var key = 0; key < fields.Length; key++)
                    if (fields.KeyAt(key) == path[segment]) found = fields.ValueAt(key);
                current = found;
            }

            return current;
        }
    }

    private static GesValue DecodeNode(ref GesSchemaReader reader, GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        var field = new GesSchemaField(schema, index);
        if (node.Optional && !reader.ReadPresence(field)) return default;
        switch (node.Kind)
        {
            case GesSchemaNodeKind.Boolean: return GesValue.GesBoolean(reader.ReadBoolean(field));
            case GesSchemaNodeKind.Tag when node.ValueKind == GesSchemaTypeKind.Failure: return GesValue.Failure(node.Tags![reader.ReadTag(field)]);
            case GesSchemaNodeKind.Tag: return GesValue.GesTag(node.Tags![reader.ReadTag(field)]);
            case GesSchemaNodeKind.Flags: return FlagMap(node.Tags!, reader.ReadFlags(field));
            case GesSchemaNodeKind.Text when node.IsBytes: return BytesValue(reader.ReadBytesValue(field));
            case GesSchemaNodeKind.Text: return node.IsTagText ? GesValue.GesTag(reader.ReadTextValue(field)) : GesValue.GesText(reader.ReadTextValue(field));
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Dice:
                var count = reader.BeginList(field);
                var rolls = new List<int>(Math.Min(count, 1024));
                for (var roll = 0; roll < count; roll++) rolls.Add((int)reader.ReadInteger(new GesSchemaField(schema, index + 1)));
                return GesValue.GesDice(rolls.ToArray());
            case GesSchemaNodeKind.Union:
                var selected = GesSchemaNumbers.Alternative(schema.Nodes, index, reader.ReadAlternative(field));
                return schema.Nodes[selected].Kind == GesSchemaNodeKind.Nothing ? default : DecodeNode(ref reader, schema, selected);
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Poly:
                var pointCount = reader.BeginList(field);
                // The count is untrusted until the points are read, so the capacity grows with the data as for a List.
                var points = new List<GesPoint>(Math.Min(pointCount, 1024));
                for (var point = 0; point < pointCount; point++) points.Add(DecodePoint(ref reader, schema, index + 1));
                return new GesPoly(points).ToValue(node.Unit);
            case GesSchemaNodeKind.List when node.ValueKind == GesSchemaTypeKind.Map:
                return DecodeHandleMap(ref reader, schema, index);
            case GesSchemaNodeKind.List:
                var length = reader.BeginList(field);
                var items = new List<GesValue>(Math.Min(length, 1024));
                for (var item = 0; item < length; item++) items.Add(DecodeNode(ref reader, schema, index + 1));
                return GesValue.GesList(items.ToArray());
            case GesSchemaNodeKind.Group when node.ValueKind is GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector:
                var spatial = DecodePoint(ref reader, schema, index);
                return node.ValueKind == GesSchemaTypeKind.Point ? GesValue.GesPoint(spatial.X, spatial.Y, spatial.Z, node.Unit) : GesValue.GesVector(spatial.X, spatial.Y, spatial.Z, node.Unit);
            case GesSchemaNodeKind.Group when node.ValueKind == GesSchemaTypeKind.Box:
                // The corners are two Points on the wire; the box orders them.
                reader.BeginNested(field);
                var lower = DecodePoint(ref reader, schema, index + 1);
                var upper = DecodePoint(ref reader, schema, schema.Nodes[index + 1].Next);
                return new GesBox(lower, upper).ToValue(node.Unit);
            case GesSchemaNodeKind.Group when node.ValueKind == GesSchemaTypeKind.Disc:
                reader.BeginNested(field);
                var center = DecodePoint(ref reader, schema, index + 1);
                var radius = schema.Nodes[index + 1].Next;
                return new GesDisc(center, radius < node.Next ? reader.ReadNumber(new GesSchemaField(schema, radius)) : 0).ToValue(node.Unit);
            case GesSchemaNodeKind.Group when node.ValueKind == GesSchemaTypeKind.Handle:
                return DecodeHandle(ref reader, schema, index);
            case GesSchemaNodeKind.Group when node.ValueKind == GesSchemaTypeKind.Duration:
                return DecodeDuration(ref reader, schema, index);
            case GesSchemaNodeKind.Group when node.ValueKind == GesSchemaTypeKind.Failure:
                reader.BeginNested(field);
                var reason = schema.Nodes[index + 1].Tags![reader.ReadTag(new GesSchemaField(schema, index + 1))];
                return GesValue.Failure(reason, DecodeNode(ref reader, schema, index + 2));
            case GesSchemaNodeKind.Group:
                reader.BeginNested(field);
                return DecodeRecord(ref reader, schema, node.SchemaName, index + 1, node.Next);
            case GesSchemaNodeKind.Integer when GesSchemaTypeNames.IsTemporal(node.ValueKind):
                return GesValue.Temporal(BytecodeKind(node.ValueKind), reader.ReadInteger(field));
            case GesSchemaNodeKind.Integer:
                return GesValue.GesInteger(reader.ReadInteger(field), node.Unit);
            default:
                var number = reader.ReadNumber(field);
                return node.ValueKind == GesSchemaTypeKind.Percentage ? GesValue.GesPercentage(number) : GesValue.GesFloat(number, node.Unit);
        }
    }

    // The components of a Point, Vector, Box corner, Poly point or Disc centre; an axis that the block leaves out is zero.
    private static GesPoint DecodePoint(ref GesSchemaReader reader, GesBoundSchema schema, int index)
    {
        ref readonly var node = ref schema.Nodes[index];
        reader.BeginNested(new GesSchemaField(schema, index));
        var (x, y, z) = (0d, 0d, 0d);
        for (var axis = index + 1; axis < node.Next; axis++)
        {
            var component = reader.ReadNumber(new GesSchemaField(schema, axis));
            switch (schema.Nodes[axis].Name)
            {
                case "x": x = component; break;
                case "y": y = component; break;
                default: z = component; break;
            }
        }

        return new GesPoint(x, y, z);
    }

    private static GesValue BytesValue(byte[] bytes)
    {
        var value = new GesValue();
        value.SetBytes(bytes);
        return value;
    }

    // Content hashes of handle states.
    /// <summary>
    /// Computes the content hash of a handle's state (specs/Schemas.md#content-hash): SHA-256 over its compact product JSON,
    /// normalized against the state schema with defaults applied and absent or <c>nothing</c> optional fields, computed
    /// fields and undeclared keys left out. It is the version of a <see cref="GesHandleVersionKind.GesHash"/> type and is
    /// available for every handle type.
    /// </summary>
    /// <param name="handleType">The handle type whose state schema normalizes the state.</param>
    /// <param name="state">A Record or Map of the state schema; the kinds and ranges of other values are not checked.</param>
    /// <returns>The content hash.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handleType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="handleType"/> has no state.</exception>
    /// <exception cref="GesWireException"><c>wire.typeMismatch</c> with the path when the state, or a value of a field that
    /// only takes Records, is no Record or Map; <c>wire.missingField</c> with the path when a field without default is missing and not optional.</exception>
    public static GesHash32 ContentHash(GesHandleType handleType, GesValue state)
    {
        if (handleType is null) throw new ArgumentNullException(nameof(handleType));
        if (handleType.Resolved.State is not { } stateSchema) throw new ArgumentException($"'@{handleType.Name}' has no state.", nameof(handleType));
        return GameEventScript.Runtime.GesContentHashWriter.Hash(stateSchema, state, handleType.Declarations);
    }

    /// <summary>
    /// Computes the content hash of a handle's state read through a projection (specs/Schemas.md#projections): the content
    /// hash of the projection's Record, normalized against the projection. It is the version of <c>@Name(:P)~</c> for a
    /// <see cref="GesHandleVersionKind.GesHash"/> type.
    /// </summary>
    /// <param name="handleType">The handle type whose state the projection narrows.</param>
    /// <param name="projection">A projection of the handle type, one of <see cref="GesHandleType.Projections"/>.</param>
    /// <param name="state">A Record of the state schema, of a schema the projection narrows, or of the projection itself.</param>
    /// <returns>The content hash of the projected state; <see langword="null"/> when the state does not pass the rule of a
    /// filtered projection, which leaves the projected handle without a version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handleType"/> or <paramref name="projection"/> is
    /// <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is no projection of the handle type.</exception>
    /// <exception cref="GesWireException">As <see cref="Project(GesSchema, GesValue)"/> and <see cref="ContentHash(GesHandleType, GesValue)"/>.</exception>
    public static GesHash32? ContentHash(GesHandleType handleType, GesSchema projection, GesValue state)
    {
        if (handleType is null) throw new ArgumentNullException(nameof(handleType));
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        if (handleType.Resolved.State is not { } stateSchema || !projection.Declaration.Narrows(stateSchema))
            throw new ArgumentException($"':{projection.Name}' is no projection of '@{handleType.Name}'.", nameof(projection));
        var projected = Project(projection.Declaration, state);
        return projected.IsNothing ? null : ProjectedHash(handleType, projection.Declaration, projected);
    }

    // The content hash of a Record of the projection.
    internal static GesHash32 ProjectedHash(GesHandleType handleType, GesResolvedDeclaration projection, GesValue projected)
        => GameEventScript.Runtime.GesContentHashWriter.Hash(projection, projected, handleType.Declarations);

    // The content hash by its definition: the state normalized, encoded as a product JSON value object, written as text and
    // hashed. GesContentHashWriter writes the same bytes directly and takes this path for every value it gives up on, so
    // this path alone reports failures.
    internal static GesHash32 JsonContentHash(GesResolvedDeclaration schema, GesValue state, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        var normalized = NormalizeState(schema, state, declarations, null, raw: schema.Scope);
        var json = GameEventScript.Runtime.GesJson.Write(new GameEventScript.Runtime.GesMessageJsonCodec().Encode(normalized, 0));
        using var sha256 = SHA256.Create();
        return GesHash32.FromBytes(sha256.ComputeHash(Encoding.UTF8.GetBytes(json)));
    }

    /// <summary>
    /// Converts a value of a projection's source, or of any schema the projection narrows, to the projection
    /// (specs/Schemas.md#projections): each taken field is read along its path, and an absent or <c>nothing</c> Record on
    /// the path leaves the field absent. A Record of the projection itself is returned unchanged. A value that does not pass
    /// the rule of a filtered projection (specs/Schemas.md#filtered-projections) on the way, its own or that of a projection
    /// it selects from, gives Nothing.
    /// </summary>
    /// <param name="projection">The projection, a schema whose <see cref="GesSchema.Source"/> is set.</param>
    /// <param name="state">A Record of a schema the projection narrows; a Map without name counts as a value of the schema
    /// at the end of the projection's sources.</param>
    /// <returns>A Record of the projection's name with the taken fields that are present, in the projection's order;
    /// Nothing when a rule does not pass.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="projection"/> is no projection.</exception>
    /// <exception cref="GesWireException"><c>wire.typeMismatch</c> with the path when the value is no Record or Map, a Record
    /// of a schema the projection does not narrow, or a Record on a path is no Record or Map.</exception>
    public static GesValue Project(GesSchema projection, GesValue state)
    {
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        if (projection.Source is null) throw new ArgumentException($"':{projection.Name}' is no projection.", nameof(projection));
        return Project(projection.Declaration, state);
    }

    // With a host's plans, an unfiltered projection of a lazy Record is a lazy Record over it (specs/HostRuntime.md#lazy-records).
    internal static GesValue Project(GesResolvedDeclaration projection, GesValue state, GesProjectedRecordPlans? plans = null)
    {
        // A Record or Map, tested without building a lazy Record's map.
        if (state.ObjectValue is not (GesValueMap or GesCustomObject)) throw new GesWireException(GesWireException.TypeMismatch, "");
        if (state.CustomTypeName == projection.Name) return state;
        var source = projection.Source!;
        // A value of the source passes as it is; one of a schema further down first converts to the source.
        if (source.IsProjection && state.CustomTypeName != source.Name)
        {
            state = Project(source, state, plans);
            if (state.IsNothing) return default;
        }
        else if (state.CustomTypeName is { } name && name != source.Name)
            throw new GesWireException(GesWireException.TypeMismatch, "");
        if (!Passes(projection, state)) return default;
        if (plans is not null && projection.Filter is null && state.ObjectValue is GesCustomObject { Lazy: { } lazy } &&
            GesProjectedRecordPlan.Project(projection, lazy, plans) is { } projected)
            return projected;
        return Select(projection, state);
    }

    // Whether the checked state of an entry passes every rule of a projection that narrows its schema, as projecting it does
    // (specs/Schemas.md#restricted-handles).
    internal static bool IsWithin(GesResolvedDeclaration projection, GesValue state)
    {
        if (projection.Source is { IsProjection: true } source) state = Project(source, state);
        return !state.IsNothing && Passes(projection, state);
    }

    // Whether a value of a projection's immediate source passes the projection's rule (specs/Schemas.md#filtered-projections);
    // true without a rule. The rule reads the value's fields and the source's computed fields, derived where the value
    // lacks them.
    internal static bool Passes(GesResolvedDeclaration projection, GesValue state)
    {
        if (projection.Filter is not { } filter) return true;
        var scope = new StateScope();
        return scope.Reset(state, projection.Source!, null, null) && GesComputedEvaluation.Evaluate(filter.Expression, scope, null).Kind == GesComputedKind.True;
    }

    /// <summary>
    /// Tests the visibility rule of a network store (specs/Network.md#visibility-rules) for one entry, as the store's owner
    /// tests it before it shows the entry to the other side: true without a rule, else whether the rule is true for the
    /// entry's full state, its handle and the party values; false and nothing hide the entry.
    /// </summary>
    /// <param name="store">The store whose owner tests the entry.</param>
    /// <param name="state">The entry's full state, a Record or Map of the type's state schema, not of the store's view.</param>
    /// <param name="handle">The entry's handle; its version is ignored.</param>
    /// <param name="partyValues">The party values of the reading party, a Map or Record keyed by their names, or Nothing for
    /// none; a party value it does not name, or names with <c>nothing</c>, is absent.</param>
    /// <returns>Whether the owner shows the entry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="store"/> or <paramref name="handle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The handle is of another type, the state is no Record or Map, or the party values
    /// are no Map or Record, name a value the network does not declare or hold a value that does not fit its declared type.</exception>
    public static bool IsVisible(GesNetworkStore store, GesValue state, GesHandle handle, GesValue partyValues = default)
    {
        if (store is null) throw new ArgumentNullException(nameof(store));
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        if (handle.TypeName != store.Type.Name) throw new ArgumentException($"'{handle}' is no handle of '@{store.Type.Name}'.", nameof(handle));
        if (state.MaterializedMap() is null) throw new ArgumentException("A state is a Record or Map.", nameof(state));
        var party = PartyValues(store.Parties, partyValues, nameof(partyValues)).AsMap();
        return store.Visibility is not { } rule || Visible(rule, store.Type.Resolved.State!, state, handle, party, new StateScope());
    }

    // Whether a visibility rule is true for an entry: the rule reads the entry's full state, the state's computed fields,
    // derived where the value lacks them, the entry's handle and the party values; a rule that gives nothing hides the entry.
    // The scope is reused, so a test allocates nothing beyond what a computed field of the state needs.
    internal static bool Visible(GesResolvedComputed rule, GesResolvedDeclaration state, GesValue value, GesHandle handle, GesValueMap? party, StateScope scope)
    {
        try
        {
            return scope.Reset(value, state, handle, party) && GesComputedEvaluation.Evaluate(rule.Expression, scope, null).Kind == GesComputedKind.True;
        }
        finally
        {
            scope.Clear();
        }
    }

    // The checked party values of a network (specs/Network.md#party-values) as a Map from name to value, with handles reduced
    // to their identity: Nothing or an empty Map or Record sets none. Each key names a party value and each value fits its
    // declared type: a handle of its type, a Boolean, a tag of its closed set, or a number of its kind, unit, integer
    // constraint and range; a nothing value leaves it absent. Anything else is an ArgumentException named after the parameter.
    internal static GesValue PartyValues(GesResolvedParty[] parties, GesValue values, string parameter)
    {
        if (values.IsNothing) return GesValue.GesMap([], []);
        var map = values.MaterializedMap() ?? throw new ArgumentException("Party values are a Map or Record.", parameter);
        var keys = new List<string>(map.Length);
        var checkedValues = new List<GesValue>(map.Length);
        for (var index = 0; index < map.Length; index++)
        {
            var key = map.KeyAt(index);
            var party = Array.Find(parties, declared => declared.Name == key) ?? throw new ArgumentException($"'{key}' is no party value of the network.", parameter);
            var value = map.ValueAt(index);
            if (value.IsNothing) continue;
            keys.Add(key);
            checkedValues.Add(PartyValue(party, value, parameter));
        }

        return GesValue.GesMap(keys.ToArray(), checkedValues.ToArray());
    }

    private static GesValue PartyValue(GesResolvedParty party, GesValue value, string parameter)
    {
        var type = party.Type;
        var fits = type.Kind switch
        {
            GesSchemaTypeKind.Boolean => value.ValueKind == GesBytecodeTypeKind.Boolean,
            GesSchemaTypeKind.Handle => value.Handle is { } handle && handle.TypeName == type.Handle!.Name && handle.Ref.IsNothing,
            GesSchemaTypeKind.Tag => value.ValueKind == GesBytecodeTypeKind.Tag && Array.IndexOf(type.Tags!, value.TextValue) >= 0,
            _ => PartyNumber(type, value)
        };
        if (!fits) throw new ArgumentException($"The value of the party value '{party.Name}' does not fit its type.", parameter);
        // A handle is an identity: a version it carries is dropped, as an `@Name` field drops it.
        return value.Handle is { } carried ? GesValue.GesHandle(carried.WithView(default, "")) : value;
    }

    // Whether a number fits a numeric party type: its kind and unit, a whole value for `integer`, and the range, compared in
    // binary64 as a field's encoding compares it.
    private static bool PartyNumber(GesResolvedType type, GesValue value)
    {
        var percent = value.ValueKind == GesBytecodeTypeKind.Percentage;
        if (!(value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float || percent) || percent != (type.Kind == GesSchemaTypeKind.Percentage) || value.ValueUnit != type.Unit)
            return false;
        var number = value.AsNumeric;
        if (double.IsNaN(number) || double.IsInfinity(number)) return false;
        if (type.Constraints.Integer && value.ValueKind != GesBytecodeTypeKind.Integer && number != Math.Floor(number)) return false;
        if (type.Constraints.Lower is { } lower && number < double.Parse(lower.Value.Canonical, CultureInfo.InvariantCulture)) return false;
        return type.Constraints.Upper is not { } upper || number <= double.Parse(upper.Value.Canonical, CultureInfo.InvariantCulture);
    }

    // The taken fields of a value of the projection's source, along their paths.
    internal static GesValue Select(GesResolvedDeclaration projection, GesValue state)
    {
        var keys = new List<string>(projection.Fields.Length);
        var values = new List<GesValue>(projection.Fields.Length);
        for (var index = 0; index < projection.Fields.Length; index++)
        {
            var path = projection.Paths[index];
            var current = state;
            var present = true;
            for (var segment = 0; segment < path.Length && present; segment++)
            {
                if (current.AsMap() is not { } map)
                    throw new GesWireException(GesWireException.TypeMismatch, FieldPath(path, segment));
                if (map.Get(path[segment].Name) is { } next && (segment == path.Length - 1 || next.Kind != GesBytecodeTypeKind.Nothing))
                    current = next;
                else present = false;
            }

            if (!present) continue;
            keys.Add(projection.Fields[index].Name);
            values.Add(current);
        }

        return GesValue.GesRecord(projection.Name, keys.ToArray(), values.ToArray());
    }

    internal static string FieldPath(GesResolvedField[] path, int count)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < count; index++)
        {
            if (index > 0) builder.Append('.');
            builder.Append(path[index].Name);
        }

        return builder.ToString();
    }

    // The base of an entry's state or of a place in it (specs/HostRuntime.md#change-bases), which is the value at the path or,
    // when an index stands on the path, the element of the first one: the canonical wire bytes through the state schema bound without parameters, hashed with FNV-1a 64 above 8 bytes, or the
    // hash of the normalized state's JSON when the schema needs parameters. Absent below an optional record that is absent; null
    // when the value cannot be encoded, the state has no such place or the element is beyond the list. GesChangeBase.Of is the
    // public form.
    internal static GesChangeBase? ChangeBase(GesHandleType type, GesValue state, in GesChangePath path)
    {
        try
        {
            return type.BaseSchema is { } schema ? WireBase(schema, state, path) : JsonBase(type, state, path);
        }
        catch (Exception exception) when (exception is GesWireException or GesMessageFormatException)
        {
            return null;
        }
    }

    // The value a byte base encodes, as ChangeBase wrote it through the state schema: the entry or the place of its base.
    // Nothing for a hashed or absent base, a type without a parameterless schema or bytes that do not decode.
    internal static GesValue BaseValue(GesHandleType type, GesChangeBase? @base, in GesChangePath path)
    {
        if (@base is not { Kind: GesChangeBaseKind.Bytes } || type.BaseSchema is not { } schema) return default;
        try
        {
            var bytes = @base.Bytes;
            if (path.IsEntry) return Decode(schema, bytes).Value;
            var node = FieldNode(schema, 0, schema.Nodes.Length, path.Name!);
            var last = path.BaseStep;
            for (var step = 1; step <= last && node >= 0; step++)
                node = IsRecord(in schema.Nodes[node]) ? FieldNode(schema, node + 1, schema.Nodes[node].Next, path.Step(step).Name) : -1;
            if (node < 0) return default;
            if (path.Step(last).Index > 0) node++;
            var reader = new GesSchemaReader(schema, bytes, node);
            return DecodeNode(ref reader, schema, node);
        }
        catch (Exception exception) when (exception is GesWireException or GesMessageFormatException)
        {
            return default;
        }
    }

    // The node of a field among the fields from start to end; -1 without one.
    private static int FieldNode(GesBoundSchema schema, int start, int end, string name)
    {
        for (var candidate = start; candidate < end; candidate = schema.Nodes[candidate].Next)
            if (schema.Nodes[candidate].Name == name) return candidate;
        return -1;
    }

    // Whether a change path goes on through a field: a record of one schema, also an optional one.
    private static bool IsRecord(in GesSchemaNode node) => node.Kind == GesSchemaNodeKind.Group && node.ValueKind == GesSchemaTypeKind.Reference;

    private static GesChangeBase? WireBase(GesBoundSchema schema, GesValue state, in GesChangePath path)
    {
        var node = -1;
        var value = state;
        if (!path.IsEntry)
        {
            var start = 0;
            var end = schema.Nodes.Length;
            var last = path.BaseStep;
            var absent = false;
            for (var step = 0; ; step++)
            {
                node = FieldNode(schema, start, end, step == 0 ? path.Name! : path.Step(step).Name);
                if (node < 0) return null;
                if (!absent)
                {
                    if (value.MaterializedMap() is not { } fields) return null;
                    if (Held(schema, start, end, fields, node, out value) >= 0) value = default;
                }

                if (step == last) break;
                ref readonly var record = ref schema.Nodes[node];
                if (!IsRecord(in record)) return null;
                if (!absent && value.IsNothing)
                {
                    if (!record.Optional) return null;
                    absent = true;
                }

                start = node + 1;
                end = record.Next;
            }

            var index = path.Step(last).Index;
            if (index > 0 && schema.Nodes[node].Kind != GesSchemaNodeKind.List) return null;
            if (absent) return GesChangeBase.Absent;
            if (index > 0)
            {
                ref readonly var list = ref schema.Nodes[node];
                if (value.ValueKind != GesBytecodeTypeKind.List) return null;
                var items = value.AsList();
                // A fixed List that holds fewer elements is filled with its default, as its encoding is.
                if (list.Fixed && items.Length < list.MaxCount && list.Default is { Kind: not GesSchemaDefaultKind.Field } fallback)
                {
                    var given = new GesValue[items.Length];
                    for (var item = 0; item < given.Length; item++) given[item] = items[item];
                    items = Filled(given, list.MaxCount, FillElement(schema, node, fallback)).AsList();
                }

                if (index > items.Length) return null;
                value = items[index - 1];
                node++;
            }
        }

        var limit = (int)Math.Max(schema.MaxByteCount, 1L);
        if (node < 0 && limit > StackBytes) return PooledBase(schema, node, in value, EntryBytes, limit);
        return StackBase(schema, node, in value, limit) ?? PooledBase(schema, node, in value, StackBytes * BufferGrowth, limit);
    }

    // Most places fit the stack and most entries the first pooled buffer; a value that does not is encoded again, which costs an
    // exception, so the buffer grows in large steps up to the largest encoding of the schema.
    private const int StackBytes = 512;
    private const int EntryBytes = 8192;
    private const int BufferGrowth = 16;

    // Apart from the walk to the place, which the stack buffer would slow down. The stack is cleared, so a place that needs less
    // takes less.
    private static GesChangeBase? StackBase(GesBoundSchema schema, int node, in GesValue value, int limit)
    {
        Span<byte> stack = stackalloc byte[Math.Min(node < 0 ? StackBytes : FirstBytes(in schema.Nodes[node], in value), limit)];
        return EncodedBase(schema, node, in value, stack);
    }

    private static GesChangeBase PooledBase(GesBoundSchema schema, int node, in GesValue value, int size, int limit)
    {
        for (; ; size *= BufferGrowth)
        {
            var count = Math.Min(size, limit);
            var rented = ArrayPool<byte>.Shared.Rent(count);
            try
            {
                if (EncodedBase(schema, node, in value, rented.AsSpan(0, count)) is { } made) return made;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    // The first buffer of a place, enough for its value where that is seen at once: a number or Boolean takes at most 9 bytes with
    // its presence bit, a UTF-16 unit at most 3, and an empty List only its count.
    private static int FirstBytes(in GesSchemaNode node, in GesValue value) => value.ValueKind switch
    {
        GesBytecodeTypeKind.Text or GesBytecodeTypeKind.Tag => Math.Min((value.AsText().Length * 3) + 16, StackBytes),
        GesBytecodeTypeKind.List => value.ObjectValue is GesValue[] { Length: 0 } && !node.Fixed ? 16 : StackBytes,
        GesBytecodeTypeKind.Nothing when value.IsFailure => StackBytes,
        GesBytecodeTypeKind.Nothing or GesBytecodeTypeKind.Boolean or GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage => 16,
        _ => StackBytes
    };

    // The base of an entry, or of the place at a node, encoded into the buffer; null when the buffer is too small and a larger
    // one can hold more.
    private static GesChangeBase? EncodedBase(GesBoundSchema schema, int node, in GesValue value, Span<byte> buffer)
    {
        try
        {
            int length;
            if (node < 0) length = Encode(schema, value, buffer);
            else
            {
                var writer = new GesSchemaWriter(schema, buffer, node);
                EncodeNode(ref writer, schema, node, value, false);
                length = writer.FinishBits();
            }

            var bytes = buffer.Slice(0, length);
            return length <= GesChangeBase.MaxBytes ? GesChangeBase.FromBytes(bytes) : GesChangeBase.FromHash(Fnv(bytes));
        }
        catch (GesWireException exception) when (exception.Code == GesWireException.BufferTooSmall && buffer.Length < schema.MaxByteCount)
        {
            return null;
        }
    }

    private static GesChangeBase? JsonBase(GesHandleType type, GesValue state, in GesChangePath path)
    {
        if (type.Resolved.State is not { } stateSchema) return null;
        GesValue value;
        if (path.IsEntry) value = NormalizeState(stateSchema, state, type.Declarations, null, raw: stateSchema.Scope);
        else
        {
            // The field alone normalizes as the whole state would, so a field base also comes from a copy that holds only
            // some of the fields, such as a projection's; a computed or undeclared field has none.
            var schema = stateSchema;
            GesResolvedField declared;
            var held = state;
            var last = path.BaseStep;
            var absent = false;
            for (var step = 0; ; step++)
            {
                var name = path.Step(step).Name;
                if (Array.Find(schema.Fields, candidate => candidate.Name == name) is not { } found) return null;
                declared = found;
                var optional = declared.Marker == GesSchemaFieldMarker.Optional;
                if (!absent)
                {
                    if (held.AsMap() is not { } fields) return null;
                    if (!HeldState(schema, declared, fields, out held))
                    {
                        if (!optional) return null;
                        held = default;
                    }
                }

                if (step == last) break;
                if (declared.Alternatives is not [{ Kind: GesSchemaTypeKind.Reference, Reference: { Kind: GesSchemaKind.Schema } next }]) return null;
                if (!absent && held.IsNothing)
                {
                    if (!optional) return null;
                    absent = true;
                }

                schema = next;
            }

            var index = path.Step(last).Index;
            if (index > 0 && declared.Alternatives is not [{ Kind: GesSchemaTypeKind.List }]) return null;
            if (absent) return GesChangeBase.Absent;
            value = held.Kind == GesBytecodeTypeKind.Nothing && declared.Marker == GesSchemaFieldMarker.Optional && !KeepsFailure(declared.Alternatives, in held)
                ? default
                : StateElement(declared.Alternatives, FillState(declared, held), declared.Name, "", type.Declarations, null, false, stateSchema.Scope);
            if (index > 0)
            {
                if (value.ValueKind != GesBytecodeTypeKind.List) return null;
                var items = value.AsList();
                if (index > items.Length) return null;
                value = items[index - 1];
            }
        }

        var json = GameEventScript.Runtime.GesJson.Write(new GameEventScript.Runtime.GesMessageJsonCodec().Encode(value, 0));
        return GesChangeBase.FromHash(Fnv(Encoding.UTF8.GetBytes(json)));
    }

    private static ulong Fnv(ReadOnlySpan<byte> bytes)
    {
        var hash = GesSchemaCanonical.FnvOffset;
        foreach (var value in bytes) hash = (hash ^ value) * GesSchemaCanonical.FnvPrime;
        return hash;
    }

    // The names that the keyed List of a clause `h.l` holds in the checked state of the entry h names, in order, each with whether
    // `unless b` lets it be left out, and whether they are Tags; none for an absent List (specs/Schemas.md#names-in-another-entry).
    internal static (List<(string Name, bool Optional)> Names, bool Tags) DeclaredNames(GesValue state, GesResolvedHandle type, GesSchemaEntryListSyntax clause)
    {
        var names = new List<(string, bool)>();
        var list = Array.Find(type.State!.Declared, field => field.Name == clause.List)!;
        var key = Array.Find(list.Alternatives[0].Element![0].Reference!.Fields, field => field.Marker == GesSchemaFieldMarker.Key)!;
        var tags = key.Alternatives[0].Kind == GesSchemaTypeKind.Tag;
        if (state.AsMap()?.Get(clause.List) is not { ValueKind: GesBytecodeTypeKind.List } entries) return (names, tags);
        var items = entries.AsList();
        for (var index = 0; index < items.Length; index++)
            if (items[index].AsMap() is { } fields && fields.Get(key.Name) is { } name)
                names.Add((name.AsText(), clause.Unless.Length > 0 && fields.Get(clause.Unless) is { } optional && optional.AsBoolean()));
        return (names, tags);
    }

    // The Record of a schema with defaults applied and absent or nothing optional fields, computed fields and undeclared keys
    // left out; `derive` then adds the computed fields of every Record in declaration order, as decoding does, for a state a
    // script reads (specs/HostRuntime.md#handles). A required field with a `:Nothing` alternative that the value leaves out
    // counts as nothing. `chosen` holds the alternative the check chose for each union of several, as for DocumentShapes, so
    // that a Map of a Map or Flags alternative stays one beside a schema. A value no check has seen comes with `raw`, the names
    // of the schema's set: it must hold every required field, also one that takes Nothing (specs/Schemas.md#content-hash).
    // A failure stays only in a field with a `:Failure` alternative and is a nothing elsewhere (specs/Schemas.md#failures).
    internal static GesValue NormalizeState(
        GesResolvedDeclaration schema,
        GesValue value,
        IReadOnlyDictionary<string, GesResolvedDeclaration> declarations,
        IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen,
        bool derive = false,
        GesFileScope? raw = null)
        => NormalizeState(schema, value, "", "", declarations, chosen is { Count: 0 } ? null : chosen, derive, raw);

    private static GesValue NormalizeState(
        GesResolvedDeclaration schema,
        GesValue value,
        string path,
        string position,
        IReadOnlyDictionary<string, GesResolvedDeclaration> declarations,
        IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen,
        bool derive,
        GesFileScope? raw)
    {
        if (value.AsMap() is not { } fields) throw new GesWireException(GesWireException.TypeMismatch, path);
        var keys = new List<string>(schema.Fields.Length);
        var values = new List<GesValue>(schema.Fields.Length);
        foreach (var field in schema.Fields)
        {
            var fieldPath = path.Length == 0 ? field.Name : path + "." + field.Name;
            if (!HeldState(schema, field, fields, out var held))
            {
                if (field.Marker == GesSchemaFieldMarker.Optional) continue;
                if (raw is not null || !GesSchemaRules.KeepsNothing(field)) throw new GesWireException(GesWireException.MissingField, fieldPath);
            }

            if (held.Kind == GesBytecodeTypeKind.Nothing && field.Marker == GesSchemaFieldMarker.Optional && !KeepsFailure(field.Alternatives, in held)) continue;
            keys.Add(field.Name);
            values.Add(StateElement(field.Alternatives, FillState(field, held), fieldPath, chosen is null ? "" : GesSchemaDocumentCheck.Join(position, field.Name), declarations, chosen, derive, raw));
        }

        if (derive && schema.Computed.Length > 0) Derive(schema.Computed, keys, values);
        return GesValue.GesRecord(schema.Name, keys.ToArray(), values.ToArray());
    }

    // Whether a value is a failure that the alternatives keep, rather than a nothing.
    internal static bool KeepsFailure(GesResolvedType[] alternatives, in GesValue value) => value.IsFailure && GesSchemaRules.FailureType(alternatives) is not null;

    // A Record of the schema as a model gives it, unchecked, with a nothing in place of each failure that no `:Failure` alternative
    // takes; a Record that holds no such failure, also a lazy one, is returned as it is.
    internal static GesValue KeptFailures(GesResolvedDeclaration schema, in GesValue value)
    {
        if (!value.HoldsFailure) return value;
        if (!schema.ReachesFailure || value.ObjectValue is not (GesCustomObject or GesValueMap)) return value.WithoutFailures();
        var lazy = (value.ObjectValue as GesCustomObject)?.Lazy;
        var isKept = true;
        foreach (var field in schema.Fields)
        {
            if ((lazy is null ? value.AsMap()!.Get(field.Name) : lazy.Get(field.Name)) is not { } held) continue;
            if (!held.IsIdentical(KeptFailures(field.Alternatives, held))) isKept = false;
        }

        if (isKept) return value;
        var map = value.AsMap()!;
        var values = new GesValue[map.Length];
        for (var index = 0; index < values.Length; index++)
        {
            var key = map.KeyAt(index);
            var field = Array.Find(schema.Fields, candidate => candidate.Name == key);
            values[index] = field is null ? map.ValueAt(index).WithoutFailures() : KeptFailures(field.Alternatives, map.ValueAt(index));
        }

        var kept = new GesValue();
        if (value.CustomTypeName is { } name) kept.SetRecord(name, map.WithValues(values));
        else kept.SetMap(map.WithValues(values));
        return kept;
    }

    private static GesValue KeptFailures(GesResolvedType[] alternatives, in GesValue value)
    {
        if (!value.HoldsFailure) return value;
        if (value.IsFailure)
        {
            if (GesSchemaRules.FailureType(alternatives) is not { } reasons) return default;
            var details = value.FailureDetails;
            if (!details.HoldsFailure) return value;
            var kept = reasons.Details is null ? details.WithoutFailures() : KeptFailures(reasons.Details, details);
            return kept.IsIdentical(details) ? value : GesValue.Failure(value.FailureTag!, kept);
        }

        foreach (var type in alternatives)
        {
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Reference when value.ObjectValue is GesCustomObject or GesValueMap && (value.CustomTypeName is not { } name || name == type.ReferenceName):
                    return KeptFailures(type.Reference!, in value);
                case GesSchemaTypeKind.List when type.Element is { } element && value.ObjectValue is GesValue[] items:
                {
                    var kept = KeptFailures(element, items);
                    if (kept is null) return value;
                    var list = new GesValue();
                    list.SetList(kept);
                    return list;
                }
                case GesSchemaTypeKind.Map when type.Element is { } element && value.ObjectValue is GesValueMap map:
                {
                    var kept = KeptFailures(element, map.ValueList);
                    if (kept is null) return value;
                    var entries = new GesValue();
                    entries.SetMap(map.WithValues(kept));
                    return entries;
                }
            }
        }

        return value.WithoutFailures();
    }

    // The items with the failures their type takes, or null when that is all of them.
    private static GesValue[]? KeptFailures(GesResolvedType[] element, GesValue[] items)
    {
        GesValue[]? result = null;
        for (var index = 0; index < items.Length; index++)
        {
            var kept = KeptFailures(element, items[index]);
            if (result is null && kept.IsIdentical(in items[index])) continue;
            result ??= (GesValue[])items.Clone();
            result[index] = kept;
        }

        return result;
    }

    // The value a record holds for a field, or its default, also that of a sibling; false without either.
    internal static bool HeldState(GesResolvedDeclaration schema, GesResolvedField field, GesValueMap fields, out GesValue value)
    {
        for (var depth = 0; depth <= schema.Fields.Length; depth++)
        {
            if (fields.Get(field.Name) is { } given)
            {
                value = given;
                return true;
            }

            switch (field.Default)
            {
                case null:
                    value = default;
                    return false;
                case { Kind: GesSchemaDefaultKind.Field } fallback:
                    var sibling = Array.Find(schema.Fields, candidate => candidate.Name == fallback.Name);
                    if (sibling is null) break;
                    field = sibling;
                    continue;
                case var fallback:
                    value = StateLiteral(field, fallback);
                    return true;
            }

            break;
        }

        value = default;
        return false;
    }

    internal static GesValue StateLiteral(GesResolvedField field, GesResolvedDefault fallback) => Literal(field, fallback);

    // The literal default of a state field as an external store fills it in (specs/HostRuntime.md#sources); nothing for a
    // field without one or with the default of a sibling field, which the commit's schema check completes.
    internal static GesValue LiteralDefault(GesResolvedField field) =>
        field.Default is { Kind: not GesSchemaDefaultKind.Field } fallback ? Literal(field, fallback) : default;

    // A fixed List with a literal default fills a shorter List of a field at its end (specs/Schemas.md#fixed-lists).
    internal static GesValue FillState(GesResolvedField field, GesValue value)
    {
        if (field.Alternatives is not [{ Exact: true } type] || field.Default is not { } fallback || fallback.Kind == GesSchemaDefaultKind.Field) return value;
        if (value.Kind != GesBytecodeTypeKind.List || value.ObjectValue is not GesValue[] items || items.Length >= type.Max!.Value) return value;
        return Filled(items, type.Max!.Value, TypeLiteral(type.Element![0], fallback));
    }

    // The element a fixed List's literal default fills a shorter List of the field with, as normalizing leaves it; null when it
    // does not fit.
    internal static GesValue? FillElement(GesResolvedType list, GesResolvedField field, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations, bool derive)
        => TryStateElement(list.Element!, TypeLiteral(list.Element![0], field.Default!), declarations, derive);

    // The literal default of a field, or of the sibling it takes its default from, as normalizing leaves it; null when it does
    // not fit.
    internal static GesValue? DefaultState(GesResolvedField field, GesValue literal, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations, bool derive)
        => TryStateElement(field.Alternatives, FillState(field, literal), declarations, derive);

    private static GesValue? TryStateElement(GesResolvedType[] alternatives, GesValue value, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations, bool derive)
    {
        try
        {
            return StateElement(alternatives, value, "", "", declarations, null, derive, null);
        }
        catch (GesWireException)
        {
            return null;
        }
    }

    // The elements followed by copies of the fill element up to the count.
    private static GesValue Filled(GesValue[] items, long count, GesValue element)
    {
        var filled = new GesValue[count];
        Array.Copy(items, filled, items.Length);
        for (var index = items.Length; index < filled.Length; index++) filled[index] = element;
        return GesValue.GesList(filled);
    }

    // The fill element of a fixed List node with a literal default, from its element node.
    private static GesValue FillElement(GesBoundSchema schema, int index, GesResolvedDefault fallback)
    {
        ref readonly var element = ref schema.Nodes[index + 1];
        return Literal(fallback, element.Kind == GesSchemaNodeKind.Integer, element.ValueKind == GesSchemaTypeKind.Percentage, element.Unit);
    }

    // Nested Records normalize against their schema, chosen by the Record's name among the alternatives; Lists and Map
    // values normalize element by element. A value takes the alternative a check chose for it, and an unchecked Map the first
    // that holds it.
    private static GesValue StateElement(
        GesResolvedType[] alternatives,
        GesValue value,
        string path,
        string position,
        IReadOnlyDictionary<string, GesResolvedDeclaration> declarations,
        IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? chosen,
        bool derive,
        GesFileScope? raw)
    {
        if (value.Kind == GesBytecodeTypeKind.Nothing)
        {
            if (!value.IsFailure) return value;
            if (GesSchemaRules.FailureType(alternatives) is not { } reasons) return default;
            if (value.FailureDetails is not { IsNothing: false } described) return value;
            return GesValue.Failure(value.FailureTag!, reasons.Details is null
                ? described.WithoutFailures()
                : StateElement(reasons.Details, described, path + ".details", chosen is null ? "" : GesSchemaDocumentCheck.Join(position, "details"), declarations, chosen, derive, raw));
        }

        GesResolvedType? taken = null;
        chosen?.TryGetValue((position, alternatives), out taken);
        if (raw is not null && TakesMapInSeveral(alternatives, value)) taken = FirstHolding(alternatives, value, raw);
        foreach (var type in taken is null ? alternatives : [taken])
        {
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Reference when type.Reference is { } reference && value.AsMap() is not null:
                {
                    var declaration = reference;
                    if (value.CustomTypeName is { } name && name != reference.Name && declarations.TryGetValue(name, out var named)) declaration = named;
                    if (declaration.Kind == GesSchemaKind.Schema && !declaration.Abstract) return NormalizeState(declaration, value, path, position, declarations, chosen, derive, raw);
                    break;
                }
                case GesSchemaTypeKind.List when type.Element is { } element && value.Kind == GesBytecodeTypeKind.List && value.ObjectValue is GesValue[] items:
                {
                    var normalized = new GesValue[items.Length];
                    for (var index = 0; index < items.Length; index++)
                        normalized[index] = StateElement(element, items[index], path + "[]", chosen is null ? "" : GesSchemaDocumentCheck.Element(position, index), declarations, chosen, derive, raw);
                    return GesValue.GesList(normalized);
                }
                case GesSchemaTypeKind.Map when type.Element is { } mapElement && value.AsMap() is { } map && value.CustomTypeName is null:
                {
                    var keys = new GesValue[map.Length];
                    var values = new GesValue[map.Length];
                    for (var index = 0; index < map.Length; index++)
                    {
                        keys[index] = map.KeyValueAt(index);
                        var entry = chosen is null ? "" : map.HandleKey(index) is { } handle ? GesSchemaDocumentCheck.Entry(position, handle) : GesSchemaDocumentCheck.Element(position, index);
                        values[index] = StateElement(mapElement, map.ValueAt(index), path + "[]", chosen is null ? "" : GesSchemaDocumentCheck.Join(entry, "value"), declarations, chosen, derive, raw);
                    }

                    return GesValue.GesMapOfKeys(keys, values);
                }
            }
        }

        // A field that only takes Records accepts no other value; other values are hashed as they are.
        if (value.AsMap() is null && Array.TrueForAll(alternatives, type => type.Kind == GesSchemaTypeKind.Reference))
            throw new GesWireException(GesWireException.TypeMismatch, path);
        return value.WithoutFailures();
    }

    // The first alternative that holds a value, or null.
    private static GesResolvedType? FirstHolding(GesResolvedType[] alternatives, GesValue value, GesFileScope scope)
    {
        foreach (var type in alternatives)
            if (GameEventScript.Runtime.Vm.GesSchemaValueCheck.Holds(type, value, scope)) return type;
        return null;
    }

    // Whether several alternatives of a union take a Map, which names no schema, so that only their checks tell which one does
    // (specs/Schemas.md#record-values).
    internal static bool TakesMapInSeveral(GesResolvedType[] alternatives, in GesValue value)
        => alternatives.Length > 1 && value.Kind == GesBytecodeTypeKind.Map && TakesMapInSeveral(alternatives);

    internal static bool TakesMapInSeveral(GesResolvedType[] alternatives)
    {
        var count = 0;
        foreach (var type in alternatives)
            if (TakesMap(type)) count++;
        return count > 1;
    }

    internal static bool TakesMap(GesResolvedType type)
        => type.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.Map or GesSchemaTypeKind.Flags or GesSchemaTypeKind.Dependent or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc;
}

// The named fields of a record literal in the field order of its schema, filled once every schema is composed and immutable
// after loading. Setting them also builds the Map that a left-out field takes, once, so that reading and encoding share it;
// encoding gives every field the Map leaves out its own default.
internal sealed class GesResolvedRecord
{
    private GesResolvedRecordEntry[] _entries = [];

    internal GesResolvedRecordEntry[] Entries
    {
        get => _entries;
        set
        {
            _entries = value;
            var keys = new string[value.Length];
            var values = new GesValue[value.Length];
            for (var index = 0; index < value.Length; index++)
            {
                var entry = value[index];
                var type = entry.Field.Alternatives[0];
                keys[index] = entry.Field.Name;
                values[index] = GesSchemaValues.Literal(entry.Value, type.Constraints.Integer, type.Kind == GesSchemaTypeKind.Percentage, type.Unit);
            }

            Value = GesValue.GesMap(keys, values);
        }
    }

    internal GesValue Value { get; private set; } = GesValue.GesMap([], []);
}

// The entry a handle of a document names while a store is read (GesSchemaDocumentEntries.cs): its handle, its checked state with
// defaults, and where a file declares it; no location for an entry without a file.
internal sealed record GesSchemaNamedEntry(string Handle, GesValue State, GesSourceLocation? Origin)
{
    internal (List<(string Name, bool Optional)> Names, bool Tags) DeclaredNames(GesResolvedHandle type, GesSchemaEntryListSyntax list) => GesSchemaValues.DeclaredNames(State, type, list);

    internal bool IsWithin(GesResolvedDeclaration projection) => GesSchemaValues.IsWithin(projection, State);
}
