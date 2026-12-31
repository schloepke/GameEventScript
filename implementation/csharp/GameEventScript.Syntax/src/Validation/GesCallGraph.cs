// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

internal enum GesRoutineKind : byte
{
    Function,
    Predicate,
    Record,
    ChangeRequestHandler
}

// A declaration that calls or is called, with what the binder notes in it. Calls name their target: a function or predicate by its
// signature, a test by its predicate and whether it has a subject, a construction or cast by its type.
internal sealed class GesRoutine(GesRoutineKind kind, string name, string target, GesSourceLocation place)
{
    internal GesRoutineKind Kind { get; } = kind;

    internal string Name { get; } = name;

    internal string Target { get; } = target;

    internal GesSourceLocation Place { get; } = place;

    internal List<string> Calls { get; } = [];

    // The first place that draws a random value.
    internal GesSourceLocation? Draw { get; set; }

    // How a call names its target. No text of one form equals one of another.
    internal static string TestTarget(string predicate, bool hasSubject) => (hasSubject ? "is/1 " : "is/0 ") + predicate;

    internal static string TypeTarget(string type) => ":" + type;
}

// The calls between the functions, predicates and record constructors of a program. They must be acyclic (specs/Language.md#functions-and-predicates),
// and no change request handler may reach a random value through them.
internal sealed class GesCallGraph
{
    private readonly List<GesRoutine> _routines;
    private readonly int[][] _calls;

    // The routines come in source order. Where two declare the same, calls mean the first.
    internal GesCallGraph(List<GesRoutine> routines)
    {
        _routines = routines;
        var targets = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < routines.Count; index++)
        {
            var routine = routines[index];
            if (routine.Kind == GesRoutineKind.ChangeRequestHandler) continue;
            targets.TryAdd(routine.Target, index);
            if (routine.Kind != GesRoutineKind.Predicate) continue;
            var count = ParameterCount(routine.Target);
            if (count > 1) continue;
            // A test means the one predicate of its name with that number of parameters.
            var test = GesRoutine.TestTarget(routine.Name, count == 1);
            if (targets.TryGetValue(test, out var other) && other >= 0 && routines[other].Target != routine.Target) targets[test] = -1;
            else targets.TryAdd(test, index);
        }

        _calls = new int[routines.Count][];
        var called = new List<int>();
        var lastCaller = new int[routines.Count];
        for (var index = 0; index < routines.Count; index++)
        {
            called.Clear();
            foreach (var call in routines[index].Calls)
            {
                if (!targets.TryGetValue(call, out var callee) || callee < 0 || lastCaller[callee] == index + 1) continue;
                lastCaller[callee] = index + 1;
                called.Add(callee);
            }

            _calls[index] = [.. called];
        }
    }

    // One path for each group of routines that reach each other: from the first of them in the sources the shortest way back to it.
    internal List<List<GesRoutine>> Cycles()
    {
        var result = new List<List<GesRoutine>>();
        var groups = Groups();
        var sizes = new int[_routines.Count];
        foreach (var group in groups) sizes[group]++;
        var from = new int[_routines.Count];
        for (var index = 0; index < _routines.Count; index++)
        {
            var size = sizes[groups[index]];
            if (size == 0 || size == 1 && Array.IndexOf(_calls[index], index) < 0) continue;
            sizes[groups[index]] = 0;
            result.Add(PathBack(index, groups, from));
        }

        return result;
    }

    // For each change request handler the first routine it reaches that draws a random value, each such routine once.
    internal List<(GesRoutine Handler, GesRoutine Reached)> Draws()
    {
        var result = new List<(GesRoutine, GesRoutine)>();
        var visited = new bool[_routines.Count];
        var pending = new Queue<int>();
        for (var index = 0; index < _routines.Count; index++)
        {
            if (_routines[index].Kind != GesRoutineKind.ChangeRequestHandler) continue;
            pending.Enqueue(index);
            while (pending.Count > 0)
            {
                foreach (var callee in _calls[pending.Dequeue()])
                {
                    if (visited[callee]) continue;
                    visited[callee] = true;
                    if (_routines[callee].Draw is not null) result.Add((_routines[index], _routines[callee]));
                    pending.Enqueue(callee);
                }
            }
        }

        return result;
    }

    private static int ParameterCount(string signature)
    {
        var start = signature.IndexOf('(') + 1;
        if (start == signature.Length - 1) return 0;
        var count = 1;
        for (var index = start; index < signature.Length; index++)
            if (signature[index] == ',') count++;
        return count;
    }

    // Each group is searched once, so all searches share the notes of where they came from.
    private List<GesRoutine> PathBack(int start, int[] groups, int[] from)
    {
        var pending = new Queue<int>();
        pending.Enqueue(start);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            foreach (var callee in _calls[current])
            {
                if (callee == start)
                {
                    var path = new List<GesRoutine> { _routines[start] };
                    for (var routine = current; routine != start; routine = from[routine] - 1) path.Add(_routines[routine]);
                    path.Add(_routines[start]);
                    path.Reverse();
                    return path;
                }

                if (groups[callee] != groups[start] || from[callee] != 0) continue;
                from[callee] = current + 1;
                pending.Enqueue(callee);
            }
        }

        throw new InvalidOperationException("A group of routines that reach each other has no cycle.");
    }

    // The number of the group each routine belongs to, a group being the routines that reach each other (Tarjan, without recursion).
    private int[] Groups()
    {
        var count = _routines.Count;
        var (group, order, lowest) = (new int[count], new int[count], new int[count]);
        var isOpen = new bool[count];
        var open = new Stack<int>();
        var path = new List<(int Routine, int Next)>();
        var (visited, groups) = (0, 0);
        for (var root = 0; root < count; root++)
        {
            if (order[root] != 0) continue;
            Enter(root);
            while (path.Count > 0)
            {
                var (routine, next) = path[^1];
                if (next < _calls[routine].Length)
                {
                    path[^1] = (routine, next + 1);
                    var callee = _calls[routine][next];
                    if (order[callee] == 0) Enter(callee);
                    else if (isOpen[callee]) lowest[routine] = Math.Min(lowest[routine], order[callee]);
                    continue;
                }

                path.RemoveAt(path.Count - 1);
                if (path.Count > 0) lowest[path[^1].Routine] = Math.Min(lowest[path[^1].Routine], lowest[routine]);
                if (lowest[routine] != order[routine]) continue;
                int member;
                do
                {
                    member = open.Pop();
                    isOpen[member] = false;
                    group[member] = groups;
                }
                while (member != routine);
                groups++;
            }
        }

        return group;

        void Enter(int routine)
        {
            order[routine] = lowest[routine] = ++visited;
            isOpen[routine] = true;
            open.Push(routine);
            path.Add((routine, 0));
        }
    }
}
