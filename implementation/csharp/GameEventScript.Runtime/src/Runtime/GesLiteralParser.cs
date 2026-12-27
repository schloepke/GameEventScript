// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBindingSegment;

namespace GameEventScript.Runtime;

internal struct GesLiteralParser
{
    internal const int MaximumInputScalars = 1048576;
    internal const int MaximumDepth = 64;
    internal const int MaximumItems = 65536;

    private readonly string _text;
    // Absent outside a running Program: Program Record constructors are then unknown types.
    private readonly GesVirtualMachine? _state;
    private int _position;
    private int _items;
    private string? _limit;

    private GesLiteralParser(string text, GesVirtualMachine? state)
    {
        _text = text;
        _state = state;
        _position = 0;
        _items = 0;
        _limit = null;
    }

    internal static GesValue Parse(in GesValue input, bool strict, GesContext context, GesVirtualMachine state)
    {
        if (input.Kind != GesBytecodeTypeKind.Text) return input.IsFailure ? input : GesValue.GesNothing();
        if (input.Length > MaximumInputScalars)
        {
            context.RuntimeBudget.Exhaust("MaxLiteralInputScalars", "Literal input exceeds the scalar limit.", MaximumInputScalars);
            return GesValue.GesNothing();
        }
        var parser = new GesLiteralParser(input.TextValue, state);
        var result = parser.Recognize();
        if (parser._limit is { } limit)
        {
            context.RuntimeBudget.Exhaust(limit, "Literal parsing exceeds the resource limit.", LimitValue(limit));
            return GesValue.GesNothing();
        }
        if (result is { } value) return value;
        if (!strict) return input;
        var unrecognized = new GesValue();
        unrecognized.SetInvalidText();
        return unrecognized;
    }

    /// <summary>Recognizes data literals outside a running Program, for the public GesValue API.</summary>
    /// <returns>The evaluated value, or <see langword="null"/> when the input is not a complete data literal.</returns>
    /// <exception cref="GesLiteralLimitException">A fixed literal parsing bound is exceeded.</exception>
    internal static GesValue? ParseData(in GesValue input)
    {
        if (input.Length > MaximumInputScalars) throw new GesLiteralLimitException("MaxLiteralInputScalars", MaximumInputScalars);
        var parser = new GesLiteralParser(input.TextValue, null);
        var result = parser.Recognize();
        if (parser._limit is { } limit) throw new GesLiteralLimitException(limit, LimitValue(limit));
        return result is { } value ? GesLiteralEvaluation.Evaluate(value) : null;
    }

    private static int LimitValue(string limit) => limit == "MaxLiteralDepth" ? MaximumDepth : MaximumItems;

    private GesValue? Recognize()
    {
        var result = ReadValue(0);
        SkipWhitespace();
        return _limit is null && _position == _text.Length ? result : null;
    }

    // The value after a Map key: key-only entries are true.
    private GesValue? ReadEntryValue(int depth)
    {
        SkipWhitespace();
        return _position < _text.Length && _text[_position] is ',' or ']' ? GesValue.GesBoolean(true) : ReadValue(depth);
    }

    private GesValue? ReadValue(int depth)
    {
        SkipWhitespace();
        if (_position == _text.Length) return null;
        if (_text[_position] is '\'' or '"')
        {
            var text = GesTextLiteralReader.Read(_text, ref _position);
            return text is null ? null : GesValue.GesText(text);
        }
        if (_text[_position] == ':')
        {
            if (StartsWithTypeName(":Vector")) return ReadSpatial(depth, point: false);
            if (StartsWithTypeName(":Point")) return ReadSpatial(depth, point: true);
        }
        if (_text[_position] == ':' && !_text.AsSpan(_position).StartsWith(":Dice[".AsSpan(), StringComparison.Ordinal) &&
            !_text.AsSpan(_position).StartsWith(":Bytes[".AsSpan(), StringComparison.Ordinal))
        {
            var saved = _position;
            var typed = ReadTyped(depth);
            if (typed is not null) return typed;
            if (_limit is not null) return null;
            _position = saved;
        }
        var dice = _text[_position] == ':' && _text.AsSpan(_position).StartsWith(":Dice".AsSpan(), StringComparison.Ordinal);
        var bytes = _text[_position] == ':' && _text.AsSpan(_position).StartsWith(":Bytes".AsSpan(), StringComparison.Ordinal);
        if (dice || bytes)
        {
            _position += dice ? 5 : 6;
            SkipWhitespace();
            if (_position == _text.Length || _text[_position] != '[') return null;
        }
        if (_text[_position] == '[')
        {
            if (depth >= MaximumDepth) return Limit("MaxLiteralDepth");
            return dice ? ReadDice() : bytes ? ReadBytes() : ReadCollection(depth + 1);
        }

        var start = _position;
        _position = GesNumberLiteral.TokenEnd(_text, _position, brackets: true);
        if (_position == start) return null;
        var token = _text.AsSpan(start, _position - start);
        if (token.SequenceEqual("true".AsSpan())) return GesValue.GesBoolean(true);
        if (token.SequenceEqual("false".AsSpan())) return GesValue.GesBoolean(false);
        if (token.SequenceEqual("nothing".AsSpan())) return GesValue.GesNothing();
        if (token[0] == '#')
        {
            var name = _text.Substring(start + 1, _position - start - 1);
            return GesTagRules.IsValidTagName(name) ? GesValue.GesTag(name) : null;
        }
        return GesTextNumberCast.Read(_text, start, _position - start, percentage: token[token.Length - 1] == '%', allowGrouping: false);
    }

    private GesValue? ReadTyped(int depth)
    {
        var formStart = _position;
        if (depth >= MaximumDepth) return Limit("MaxLiteralDepth");
        _position++;
        var name = ReadName();
        if (name is null || !GesText.IsTypeName(name)) return null;
        var builtin = GesLiteralForms.FormName(name);
        // Built-in names are case-sensitive; user Record definitions retain their declared spelling.
        var isBuiltin = GesLiteralForms.IsBuiltinName(name);
        GesBindingSegment.Entry? constructor = null;
        if (!isBuiltin)
        {
            if (_state is null) return null;
            foreach (var binding in _state.Program.Bindings.Entries)
                if (binding.Kind == GesBinaryBindKind.Record && _state.FetchStringByPointer(binding.Name) == name) { constructor = binding; break; }
            if (constructor is null) return null;
        }
        SkipWhitespace();
        // `:Dice [...]` with whitespace is the Dice result literal, read after this form fails.
        if (!Consume('(')) return null;
        SkipWhitespace();
        if (builtin is "handler" or "message" && _position < _text.Length && GesText.IsAsciiUpper(_text[_position]))
            return ReadMessageForm(depth + 1, builtin == "handler", formStart);
        if (builtin == "handlerSet") return ReadHandlerSet();
        if (builtin == "type")
        {
            // `:Type(...)` holds one type reference, never a value.
            if (GesTypeReferenceText.Read(_text, ref _position) is not { } reference) return null;
            SkipWhitespace();
            return Consume(')') ? GesValue.GesType(GesTypeReference.FromParts(reference)) : null;
        }
        var labels = new List<string>();
        // Labels are checked through a set: a form may hold up to MaxLiteralItems of them.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var values = new List<GesValue>();
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= MaximumItems) return Limit("MaxLiteralItems");
                var saved = _position;
                var label = ReadKey();
                SkipWhitespace();
                if (label is null || !Consume(':')) { label = "_"; _position = saved; }
                else if (!GesText.IsFieldName(label)) return null;
                else if (!seen.Add(label)) return null;
                SkipWhitespace();
                GesValue? value;
                if (builtin == "series" && (label == "kind" || label == "_" && values.Count == 0) && _position < _text.Length && _text[_position] is >= 'a' and <= 'z')
                {
                    var valueStart = _position;
                    var kind = ReadName();
                    if (kind is "fibonacci" or "factorial") value = GesValue.GesText(kind);
                    else { _position = valueStart; value = ReadValue(depth + 1); }
                }
                else value = ReadValue(depth + 1);
                if (value is not { } item) return null;
                labels.Add(label);
                values.Add(item);
                var separator = Separator(')');
                if (separator < 0) return null;
                if (separator > 0) break;
            }
            if (_position == 0 || _text[_position - 1] != ')') return null;
        }
        if (isBuiltin && GesDataConstruction.Positions(builtin, labels) is null) return null;
        if (constructor is { } record)
        {
            var allowed = new List<string>();
            foreach (var parameter in record.ArgumentNames) allowed.Add(_state!.FetchStringByPointer(parameter));
            var count = 0;
            foreach (var label in labels)
            {
                if (label == "_") count++;
                else if (!allowed.Contains(label)) return null;
            }
            if (count > allowed.FindAll(label => label == "_").Count) return null;
        }
        return new GesLiteralNode(builtin, labels.ToArray(), values.ToArray(), constructor, formStart).Value;
    }

    private GesValue? ReadMessageForm(int depth, bool handler, int formStart)
    {
        if (handler)
        {
            if (ReadSignature() is not { } signature) return null;
            SkipWhitespace();
            return Consume(')') ? GesValue.GesHandler(signature) : null;
        }

        var name = ReadName();
        if (name is null) return null;
        try { _ = GesMessageSignature.Create(name, null); }
        catch (ArgumentException) { return null; }
        SkipWhitespace();
        if (!Consume('(')) return null;
        SkipWhitespace();
        var labels = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var values = new List<GesValue>();
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= MaximumItems) return Limit("MaxLiteralItems");
                var saved = _position;
                var label = ReadKey();
                SkipWhitespace();
                if (label is null || !Consume(':')) { label = "_"; _position = saved; }
                else if (!GesText.IsFieldName(label)) return null;
                else if (!seen.Add(label)) return null;
                var value = ReadValue(depth);
                if (value is not { } item) return null;
                labels.Add(label);
                values.Add(item);
                var separator = Separator(')');
                if (separator < 0) return null;
                if (separator > 0) break;
            }
        }
        SkipWhitespace();
        GesValue result = new GesLiteralNode("@message:" + name, labels.ToArray(), values.ToArray(), null, formStart).Value;
        if (_text.AsSpan(_position).StartsWith("with".AsSpan(), StringComparison.Ordinal))
        {
            _position += 4;
            var tags = new List<GesValue>();
            do
            {
                var value = ReadValue(depth);
                if (value is not { } tag) return null;
                tags.Add(tag);
                SkipWhitespace();
            } while (Consume(','));
            result = Tagged(result, tags, formStart);
        }
        if (Consume(')')) return result;
        return null;
    }

    // A signature `Name(label, _)` of a Handler or handler set; the caller closes the form.
    private GesMessageSignature? ReadSignature()
    {
        var name = ReadName();
        if (name is null) return null;
        try { _ = GesMessageSignature.Create(name, null); }
        catch (ArgumentException) { return null; }
        SkipWhitespace();
        if (!Consume('(')) return null;
        SkipWhitespace();
        var labels = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= MaximumItems) { _ = Limit("MaxLiteralItems"); return null; }
                var label = ReadName();
                if (label is null) return null;
                if (label != "_" && !GesText.IsFieldName(label)) return null;
                if (label != "_" && !seen.Add(label)) return null;
                labels.Add(label);
                var separator = Separator(')');
                if (separator < 0) return null;
                if (separator > 0) break;
            }
        }
        return GesMessageSignature.Create(name, labels);
    }

    // `:HandlerSet(Name(labels), ...)`: distinct signatures; a repeated one makes the form no literal.
    private GesValue? ReadHandlerSet()
    {
        var signatures = new List<GesMessageSignature>();
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items++ >= MaximumItems) return Limit("MaxLiteralItems");
                if (ReadSignature() is not { } signature) return null;
                signatures.Add(signature);
                var separator = Separator(')');
                if (separator < 0) return null;
                if (separator > 0) break;
            }
        }
        return GesHandlerSetValue.FromOwned(signatures.ToArray()) is { } set ? GesValue.GesHandlerSet(set) : null;
    }

    private static GesValue Tagged(GesValue message, List<GesValue> tags, int formStart)
    {
        var list = new GesValue();
        list.SetList(tags.ToArray());
        return new GesLiteralNode("message", ["_", "tags"], [message, list], null, formStart).Value;
    }

    // Callers skip any permitted whitespace first; a type name follows its `:` directly, like the source type token.
    private string? ReadName()
    {
        var start = _position;
        while (_position < _text.Length && IsNameCharacter(_text[_position])) _position++;
        return _position == start ? null : _text.Substring(start, _position - start);
    }

    private static bool IsNameCharacter(char value) => value is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_';

    // The complete type name must match: `:VectorClock(...)` and `:Point_Of(...)` are Record constructors.
    private bool StartsWithTypeName(string name)
    {
        if (!_text.AsSpan(_position).StartsWith(name.AsSpan(), StringComparison.Ordinal)) return false;
        var end = _position + name.Length;
        return end == _text.Length || _text[end] is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_');
    }

    private GesValue? ReadSpatial(int depth, bool point)
    {
        _position += point ? 6 : 7;
        SkipWhitespace();
        if (!Consume('(')) return null;
        if (depth >= MaximumDepth) return Limit("MaxLiteralDepth");
        var x = 0d;
        var y = 0d;
        var z = 0d;
        GesQuantityUnit? unit = null;
        bool? labeled = null;
        var previousIndex = -1;
        SkipWhitespace();
        if (!Consume(')'))
        {
            while (_position < _text.Length)
            {
                if (_items >= MaximumItems) return Limit("MaxLiteralItems");
                _items++;
                var hasLabel = _text[_position] is 'x' or 'y' or 'z';
                if (labeled.HasValue && labeled != hasLabel) return null;
                labeled = hasLabel;
                var index = previousIndex + 1;
                if (hasLabel)
                {
                    index = _text[_position++] - 'x';
                    SkipWhitespace();
                    if (!Consume(':')) return null;
                    SkipWhitespace();
                }
                if (hasLabel && index == previousIndex) return null;
                if (index > 2 || index <= previousIndex || previousIndex >= 0 && index != previousIndex + 1) return null;
                previousIndex = index;
                var start = _position;
                _position = GesNumberLiteral.TokenEnd(_text, _position, brackets: false);
                if (_position == start) return null;
                var value = GesTextNumberCast.Read(_text, start, _position - start, percentage: _text[_position - 1] == '%', allowGrouping: false);
                if (value is not { } component) return null;
                if (component.Kind is not (GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage))
                    return null;
                if (unit.HasValue && unit != component.Unit) return null;
                unit = component.Unit;
                var number = component.AsNumeric;
                if (double.IsNaN(number)) return null;
                switch (index)
                {
                    case 0: x = number; break;
                    case 1: y = number; break;
                    case 2: z = number; break;
                }
                var separator = Separator(')');
                if (separator < 0) return null;
                if (separator > 0) return CreateSpatial(point, x, y, z, unit.Value);
            }
            return null;
        }
        return CreateSpatial(point, x, y, z, GesQuantityUnit.UnitNone);
    }

    private static GesValue CreateSpatial(bool point, double x, double y, double z, GesQuantityUnit unit)
        => point ? GesValue.GesPoint(x, y, z, unit) : GesValue.GesVector(x, y, z, unit);

    private GesValue? ReadDice()
    {
        _position++;
        SkipWhitespace();
        if (Consume(']')) return CreateDice(Array.Empty<int>());
        var rolls = new List<int>();
        while (_position < _text.Length)
        {
            if (_items >= MaximumItems) return Limit("MaxLiteralItems");
            _items++;
            if (_text[_position] is < '0' or > '9') return null;
            var value = ReadValue(0);
            if (value is not { } roll) return null;
            if (roll.Kind != GesBytecodeTypeKind.Integer || roll.Unit != GesQuantityUnit.UnitNone || roll.IntegerValue is <= 0 or > int.MaxValue)
                return null;
            rolls.Add((int)roll.IntegerValue);
            var separator = Separator(']');
            if (separator < 0) return null;
            if (separator > 0) return CreateDice(rolls.ToArray());
        }
        return null;
    }

    // `:Bytes[...]` holds integer literals from 0 to 255.
    private GesValue? ReadBytes()
    {
        _position++;
        SkipWhitespace();
        var bytes = new List<byte>();
        if (Consume(']')) return GesValue.GesBytes([]);
        while (_position < _text.Length)
        {
            if (_items >= MaximumItems) return Limit("MaxLiteralItems");
            _items++;
            if (_text[_position] is < '0' or > '9') return null;
            var value = ReadValue(0);
            if (value is not { } item || item.Kind != GesBytecodeTypeKind.Integer || item.Unit != GesQuantityUnit.UnitNone || item.IntegerValue is < 0 or > 255)
                return null;
            bytes.Add((byte)item.IntegerValue);
            var separator = Separator(']');
            if (separator < 0) return null;
            if (separator > 0) return GesValue.GesBytes(bytes.ToArray());
        }
        return null;
    }

    private static GesValue CreateDice(int[] rolls)
    {
        var result = new GesValue();
        result.SetDice(rolls);
        return result;
    }

    private GesValue? ReadCollection(int depth)
    {
        _position++;
        SkipWhitespace();
        if (Consume(']')) return EmptyList();
        var contentStart = _position;
        if (Consume(':'))
        {
            SkipWhitespace();
            if (Consume(']')) return CreateMap(new Dictionary<string, GesValue>(StringComparer.Ordinal));
            // A leading typed literal, such as [:Dice[]], is a List item.
            _position = contentStart;
        }

        var saved = _position;
        var key = ReadKey();
        SkipWhitespace();
        var isMap = key is not null && Consume(':');
        _position = saved;
        var list = isMap ? null : new List<GesValue>();
        var map = isMap ? new List<KeyValuePair<string, GesValue>>() : null;
        while (_position < _text.Length)
        {
            if (_items >= MaximumItems) return Limit("MaxLiteralItems");
            _items++;
            GesValue? value;
            if (isMap)
            {
                SkipWhitespace();
                key = ReadKey();
                if (key is null) return null;
                SkipWhitespace();
                if (!Consume(':')) return null;
                value = ReadEntryValue(depth);
                if (value is not { } entry) return null;
                map!.Add(new(key, entry));
            }
            else
            {
                value = ReadValue(depth);
                if (value is not { } item) return null;
                list!.Add(item);
            }
            var separator = Separator(']');
            if (separator < 0) return null;
            if (separator > 0)
            {
                if (isMap)
                {
                    var keys = new string[map!.Count]; var values = new GesValue[map.Count];
                    for (var i = 0; i < keys.Length; i++) { keys[i] = map[i].Key; values[i] = map[i].Value; }
                    return new GesLiteralNode("@map", keys, values).Value;
                }
                var result = new GesValue();
                result.SetList(list!.ToArray());
                return result;
            }
        }
        return null;
    }

    private string? ReadKey()
    {
        SkipWhitespace();
        if (_position < _text.Length && _text[_position] is '\'' or '"') return GesTextLiteralReader.Read(_text, ref _position);
        var start = _position;
        if (_position == _text.Length || _text[_position] is < 'a' or > 'z') return null;
        _position++;
        while (_position < _text.Length && _text[_position] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') _position++;
        return _text.Substring(start, _position - start);
    }

    private static GesValue EmptyList()
    {
        var value = new GesValue();
        value.SetList(Array.Empty<GesValue>());
        return value;
    }

    private static GesValue CreateMap(Dictionary<string, GesValue> entries)
    {
        var keys = new string[entries.Count];
        var values = new GesValue[entries.Count];
        var index = 0;
        foreach (var entry in entries)
        {
            keys[index] = entry.Key;
            values[index++] = entry.Value;
        }
        var value = new GesValue();
        value.SetMap(new GesValueMap(keys, values, keys.Length));
        return value;
    }

    // Ends one container entry: 1 when the container closes, 0 when another entry follows, -1 on failure.
    // Inlining keeps `parse` collection loops as fast as the former inline separator code (measured on
    // Vector, List and Map literals).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Separator(char close)
    {
        SkipWhitespace();
        if (Consume(close)) return 1;
        if (!Consume(',')) return -1;
        SkipWhitespace();
        return _position == _text.Length || _text[_position] == close ? -1 : 0;
    }

    private GesValue? Limit(string name)
    {
        _limit ??= name;
        return null;
    }

    private bool Consume(char value)
    {
        if (_position == _text.Length || _text[_position] != value) return false;
        _position++;
        return true;
    }

    private void SkipWhitespace()
    {
        while (_position < _text.Length && IsWhitespace(_text[_position])) _position++;
    }

    private static bool IsWhitespace(char value) => value is ' ' or '\t' or '\r' or '\n';
}
