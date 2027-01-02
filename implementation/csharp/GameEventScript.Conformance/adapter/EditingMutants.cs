// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Syntax;

// Breaks the texts of corpus cases at one place and asks for help around it: every request has to get an answer that lies inside the texts.
internal static class EditingMutants
{
    private static readonly string[] Pieces = ["(", ")", "{", "}", "[", "]", ":", "@", "#", "$", ".", ",", "|", "\n", "\"", "let ", "if ", "on ", "emit ", "import ", "schema ", "as ", "be ", "x", "Hit", "//", "é", "\U0001F600", "\uFEFF"];

    internal static object Run(JsonElement cases, int count)
    {
        var random = new Random(20270102);
        var problems = new List<string>();
        var tests = cases.EnumerateArray().Select(test => (Test: test, Texts: EditingObservations.Texts(test))).Where(test => test.Texts.Scripts.Count + test.Texts.Documents.Count + (test.Texts.Schemas?.Count ?? 0) > 0).ToArray();
        var (places, completions, hovers, definitions, slowest) = (0, 0, 0, 0, 0.0);
        for (var round = 0; round < count; round++)
        {
            var (test, texts) = tests[round % tests.Length];
            if (round >= tests.Length) (test, texts) = tests[random.Next(tests.Length)];
            List<List<GesSchemaSource>> groups = [[.. texts.Scripts], [.. texts.Schemas ?? []], [.. texts.Documents]];
            var filled = groups.Where(group => group.Count > 0).ToArray();
            var chosen = filled[random.Next(filled.Length)];
            var broken = random.Next(chosen.Count);
            var (text, place) = Break(chosen[broken].Text, random);
            chosen[broken] = new GesSchemaSource(chosen[broken].Name, text);
            var id = $"{test.GetProperty("id").GetString()} {chosen[broken].Name} at {place} of round {round}";
            try
            {
                var editor = EditingObservations.Editor(test, (groups[0], texts.Schemas is null ? null : groups[1], groups[2]));
                foreach (var offset in new[] { place, Math.Min(place + 1, text.Length), random.Next(text.Length + 1), random.Next(text.Length + 1), text.Length })
                {
                    var watch = Stopwatch.StartNew();
                    Check(editor, chosen[broken].Name, text, offset, problem => problems.Add($"{id}, asked at {offset}: {problem}"));
                    slowest = Math.Max(slowest, watch.Elapsed.TotalMilliseconds);
                    places++;
                    completions += editor.Completion(chosen[broken].Name, offset).Items.Count > 0 ? 1 : 0;
                    hovers += editor.Hover(chosen[broken].Name, offset) is null ? 0 : 1;
                    definitions += editor.Definition(chosen[broken].Name, offset).Count > 0 ? 1 : 0;
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                problems.Add($"{id}: {exception}");
            }
        }

        return new { sources = count, places, completions, hovers, definitions, slowestMilliseconds = slowest, problems };
    }

    private static (string Text, int Place) Break(string text, Random random)
    {
        // A source holds whole characters only.
        var place = Whole(random.Next(text.Length + 1));
        var length = Whole(Math.Min(place + random.Next(1, 12), text.Length)) - place;
        return random.Next(4) switch
        {
            0 => (text[..place] + text[(place + length)..], place),
            1 => (text[..place] + Pieces[random.Next(Pieces.Length)] + text[place..], place),
            2 => (text[..place] + Pieces[random.Next(Pieces.Length)] + text[(place + length)..], place),
            _ => (text[..place], place)
        };

        int Whole(int index) => index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) ? index + 1 : index;
    }

    private static void Check(GesEditor editor, string name, string text, int offset, Action<string> report)
    {
        var list = editor.Completion(name, offset);
        if (list.Start < 0 || list.Start > offset || list.End < offset || list.End > text.Length) report($"completion replaces {list.Start} to {list.End} of {text.Length}");
        if (list.Items.Select(item => item.Label).Distinct(StringComparer.Ordinal).Count() != list.Items.Count) report("completion offers a name twice");
        if (list.Items.Any(item => item.Insert.Length == 0 || item.Label.Length == 0)) report("completion offers an empty name");
        if (editor.Hover(name, offset) is { } hover && (hover.Start < 0 || hover.Start > offset || hover.End < offset || hover.End > text.Length)) report($"hover is about {hover.Start} to {hover.End} of {text.Length}");
        foreach (var place in editor.Definition(name, offset)) Inside(place, "definition");
        if (editor.KeyAt(name, offset) is not { } key) return;
        foreach (var source in editor.Documents.Concat<GesEditText>(editor.Scripts?.Scripts ?? []).Concat(editor.Schemas.Sources))
            foreach (var use in editor.Uses(source, key)) Inside(use.Place, "a use");

        void Inside(GesEditPlace place, string kind)
        {
            if (place.Start < 0 || place.End <= place.Start || place.End > EditingObservations.Original(place.Source).Length) report($"{kind} is {place.Start} to {place.End} of {place.Source.Name}");
        }
    }
}
