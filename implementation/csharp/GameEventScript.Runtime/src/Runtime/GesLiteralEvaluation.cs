// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using static GameEventScript.Api.GesBindingSegment;

namespace GameEventScript.Runtime;
// Parser-private nodes never escape into a public value or a Program.
// Offset is the source position of a typed form, reported by document limit errors.
// A Map node with handle keys carries every key as a value in Keys; Labels then stays unused.
internal sealed record GesLiteralNode(string Type, string[] Labels, GesValue[] Arguments, GesBindingSegment.Entry? Constructor = null, int Offset = 0, GesValue[]? Keys = null)
{
    internal GesValue Value => new()
    {
        Kind = GesBytecodeTypeKind.Custom,
        ObjectValue = this
    };
}

internal sealed class GesLiteralEvaluation
{
    private sealed record Operation(GesLiteralNode Node, int[] Inputs);
    // Data-only evaluation has no Host and uses the default host limit for its Range item total.
    private static readonly int DataRangeItems = new GesRuntimeLimits().MaxRangeItems;
    private readonly List<Operation> _operations = new();
    private readonly List<GesValue> _results = new();
    // Both are absent for data-only evaluation, which never contains constructor nodes.
    private readonly GesVirtualMachine? _state;
    private readonly GesContext? _context;
    private readonly ushort _destination;
    private long _materializedRangeItems;
    private int _next;
    // Documents reject explicit forms whose construction fails instead of reading them as nothing.
    private bool _document;
    private int _invalidOffset = -1;
    private GesLiteralEvaluation(GesValue root, GesVirtualMachine? state, GesContext? context, ushort destination)
    {
        _state = state;
        _context = context;
        _destination = destination;
        Add(root);
    }

    internal static void Start(GesValue root, GesVirtualMachine state, GesContext context, ushort destination)
    {
        if (!ContainsNode(root))
        {
            state.SetValue(destination, root);
            return;
        }

        new GesLiteralEvaluation(root, state, context, destination).Run();
    }

    /// <exception cref="GesLiteralLimitException">A fixed literal limit or the default MaxRangeItems total is exceeded.</exception>
    internal static GesValue Evaluate(GesValue root)
    {
        if (!ContainsNode(root))
            return root;
        var evaluation = new GesLiteralEvaluation(root, null, null, 0);
        evaluation.Run();
        return evaluation._results[evaluation._results.Count - 1];
    }

    /// <summary>Evaluates a document root; a failed explicit construction stops with its source offset.</summary>
    /// <returns>The value, or <see langword="null"/> with <paramref name="invalidOffset"/> set when an explicit form
    /// other than <c>:Nothing(...)</c> constructs nothing.</returns>
    /// <exception cref="GesLiteralLimitException">The default MaxRangeItems total is exceeded.</exception>
    internal static GesValue? EvaluateDocument(GesValue root, out int invalidOffset)
    {
        var evaluation = new GesLiteralEvaluation(root, null, null, 0) { _document = true };
        evaluation.Run();
        invalidOffset = evaluation._invalidOffset;
        return invalidOffset >= 0 ? null : evaluation._results[evaluation._results.Count - 1];
    }

    private static bool ContainsNode(GesValue value)
    {
        if (value.ObjectValue is GesLiteralNode)
            return true;
        if (value.ObjectValue is GesValue[] list)
        {
            foreach (var item in list)
                if (ContainsNode(item))
                    return true;
        }

        if (value.ObjectValue is GesValueMap map)
        {
            for (var i = 0; i < map.Length; i++)
                if (ContainsNode(map.ValueAt(i)))
                    return true;
        }

        return false;
    }

    private int Add(GesValue value)
    {
        GesLiteralNode node;
        if (value.ObjectValue is GesLiteralNode literal)
            node = literal;
        else if (value.ObjectValue is GesValue[] list && value.Kind == GesBytecodeTypeKind.List)
            node = new("@list", [], list);
        else if (value.ObjectValue is GesValueMap map && value.Kind == GesBytecodeTypeKind.Map)
        {
            var keys = new string[map.Length];
            var values = new GesValue[map.Length];
            var handleKeys = map.HasHandleKeys ? new GesValue[map.Length] : null;
            for (var i = 0; i < map.Length; i++)
            {
                keys[i] = map.KeyAt(i);
                values[i] = map.ValueAt(i);
                if (handleKeys is not null) handleKeys[i] = map.KeyValueAt(i);
            }

            node = new("@map", keys, values, Keys: handleKeys);
        }
        else
            node = new("@value", [], [value]);
        var inputs = new int[node.Type == "@value" ? 0 : node.Arguments.Length];
        for (var i = 0; i < inputs.Length; i++)
            inputs[i] = Add(node.Arguments[i]);
        var index = _operations.Count;
        _operations.Add(new(node, inputs));
        _results.Add(default);
        return index;
    }

    // One parse materializes at most MaxRangeItems Range items into Lists in total, not only per Range. Data-only
    // evaluation throws GesLiteralLimitException; a Host exhausts the handler.
    private bool WithinRangeItems(long count, int offset)
    {
        var limit = _context?.RuntimeLimits.MaxRangeItems ?? DataRangeItems;
        if (limit <= 0)
            return true;
        // The total never exceeds the limit, so comparing against the remaining budget cannot overflow.
        if (count <= limit - _materializedRangeItems)
        {
            _materializedRangeItems += count;
            return true;
        }

        if (_context is null)
            throw new GesLiteralLimitException(nameof(GesRuntimeLimits.MaxRangeItems), limit) { Offset = offset };
        _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxRangeItems), "Literal parsing materializes more Range items than the limit.", limit);
        return false;
    }

    internal void Resume(GesValue value)
    {
        _results[_next++] = value;
        Run();
    }

    private void Run()
    {
        while (_next < _operations.Count && _context?.RuntimeBudget.IsExhausted != true)
        {
            var operation = _operations[_next];
            var node = operation.Node;
            var args = new GesValue[operation.Inputs.Length];
            for (var i = 0; i < args.Length; i++)
                args[i] = _results[operation.Inputs[i]];
            if (node.Constructor is { } constructor && _state is not null)
            {
                _state.ClearStage();
                var unnamed = 0;
                foreach (var parameter in constructor.ArgumentNames)
                {
                    var label = _state.FetchStringByPointer(parameter);
                    var match = -1;
                    for (var i = label == "_" ? unnamed : 0; i < node.Labels.Length; i++)
                        if (node.Labels[i] == label)
                        {
                            match = i;
                            if (label == "_")
                                unnamed = i + 1;
                            break;
                        }

                    _state.StageValue(match < 0 ? default : args[match]);
                }

                if (_state.State == GesVirtualMachine.StateValue.Processing && _state.CallAddress(constructor.EntryAddress, _destination))
                    _state.CallStack[_state.CallStackPointer - 1].LiteralContinuation = this;
                return;
            }

            GesValue result;
            if (node.Type == "@value")
                result = node.Arguments[0];
            else if (node.Type == "@list")
            {
                result = new();
                result.SetList(args);
            }
            else if (node.Type == "@map" && node.Keys is not null)
            {
                result = new();
                result.SetMap(GesValueMap.FromKeyValues(node.Keys, args)!);
            }
            else if (node.Type == "@map")
            {
                var fields = new Dictionary<string, GesValue>(System.StringComparer.Ordinal);
                for (var i = 0; i < args.Length; i++)
                    fields[node.Labels[i]] = args[i];
                var keys = new string[fields.Count];
                var values = new GesValue[fields.Count];
                var index = 0;
                foreach (var field in fields)
                {
                    keys[index] = field.Key;
                    values[index++] = field.Value;
                }

                result = new();
                result.SetMap(new GesValueMap(keys, values, values.Length));
            }
            else if (node.Type.StartsWith("@message:", System.StringComparison.Ordinal))
            {
                var arguments = new GesMessageArgument[args.Length];
                for (var i = 0; i < args.Length; i++)
                    arguments[i] = new(node.Labels[i], args[i]);
                result = GesValue.GesMessage(GameEventScriptMessage.Create(node.Type.Substring(9), arguments));
            }
            else
            {
                if (node.Type == "list" && args.Length == 1 && args[0].Kind == GesBytecodeTypeKind.Range && !WithinRangeItems(args[0].CollectionCount, node.Offset))
                    return;
                result = GesDataConstruction.Create(node.Type, node.Labels, args, _state, _context);
                // Only `:Nothing(...)` and `:Failure(...)` construct a nothing on purpose.
                if (_document && result.Kind == GesBytecodeTypeKind.Nothing && node.Type != "nothing" && !(node.Type == "failure" && result.IsFailure))
                {
                    _invalidOffset = node.Offset;
                    return;
                }
            }
            _results[_next++] = result;
        }

        if (_next == _operations.Count)
            _state?.SetValue(_destination, _results[_results.Count - 1]);
    }
}
