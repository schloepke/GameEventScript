// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A checked build file (specs/Build.md): the typed model that the generated GesBuild code reads, the document's node
// tree that gives every value its position, and the steps, sets and targets with their references. Validate reports what
// the schema cannot state: names shared by steps and targets, the fields each step kind needs, references, cycles and
// overlapping outputs.
internal sealed class BuildFile
{
    internal readonly record struct Diagnostic(int Offset, string Code, string Message);

    // A file-list entry: a pattern, whether it may match nothing, and its position.
    internal readonly record struct Input(string Pattern, bool Optional, int Offset);

    // A file or folder a step writes, normalized, with its position.
    internal readonly record struct Output(string Path, bool Folder, int Offset);

    // A dependency on another step, at the reference or input that states it.
    internal readonly record struct Edge(int Step, int Offset);

    internal sealed class Step(int index, string kind, string name, int offset, GesBuild_Step model, GesDocumentNode? node)
    {
        internal int Index { get; } = index;

        // The head word: generate, layout, hash, schemas, documents, scripts, compile, export, run or copy.
        internal string Kind { get; } = kind;

        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal GesBuild_Step Model { get; } = model;

        internal GesDocumentNode? Node { get; } = node;

        // The fields every step kind takes: after and systems.
        internal IGesBuild_StepCommon Common { get; init; } = null!;

        internal List<string>? Systems { get; set; }

        internal string? Set { get; set; }

        internal int SetOffset { get; set; }

        internal List<Input> Files { get; } = [];

        internal List<string> Exclude { get; } = [];

        internal int FilesOffset { get; set; }

        internal List<Output> Outputs { get; } = [];

        internal List<Edge> Dependencies { get; } = [];

        // `kind name`, as step lines name a step.
        internal string Title => Kind + " " + Name;

        // Whether the step runs on this system.
        internal bool RunsHere => Systems is null || Systems.Contains(BuildFile.System);

        // Whether the CLI runs the step in process; run and copy steps follow later.
        internal bool IsCliStep => Kind is not ("run" or "copy");
    }

    internal sealed class Set(string name, int offset)
    {
        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal List<Input> Files { get; } = [];

        internal List<(string Name, int Offset)> With { get; } = [];

        // The entries of `parameters`: the name, the literal as written (null when the value is no number) and its position.
        internal List<(string Name, string? Literal, string Kind, int Offset)> Parameters { get; } = [];
    }

    internal sealed class Target(string name, int offset)
    {
        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal List<(string Name, int Offset)> Members { get; } = [];

        internal List<(string Name, int Offset)> Includes { get; } = [];
    }

    // The system this CLI runs on, as `systems` names it.
    internal static string System => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    private BuildFile(string text, GesBuild model, GesDocumentNode root)
    {
        Text = text;
        Model = model;
        Root = root;
    }

    internal string Text { get; }

    internal GesBuild Model { get; }

    internal GesDocumentNode Root { get; }

    internal List<Step> Steps { get; } = [];

    internal List<Set> Sets { get; } = [];

    internal List<Target> Targets { get; } = [];

    internal List<Diagnostic> Diagnostics { get; } = [];

    // Reads a checked build file; the document check has passed, so reading the model and the tree succeeds.
    internal static BuildFile Read(string text)
    {
        var model = GesBuild.FromDocument(text);
        var root = GesDocumentReader.Read(text, names: true).Root!;
        var file = new BuildFile(text, model, root);
        file.Collect();
        file.Validate();
        return file;
    }

    // The 1-based line and column of an offset of the text.
    internal (int Line, int Column) Location(int offset) => GesDocumentSyntax.Location(Text, offset);

    internal Step? FindStep(string name) => Steps.Find(step => step.Name == name);

    internal Set? FindSet(string name) => Sets.Find(set => set.Name == name);

    internal Target? FindTarget(string name) => Targets.Find(target => target.Name == name);

    private void Collect()
    {
        var setList = Field(Root, "sets");
        for (var index = 0; index < (Model.Sets?.Count ?? 0); index++)
        {
            var model = Model.Sets![index];
            var node = Item(setList, index);
            var set = new Set(model.Name, Start(Field(node, "name"), node));
            AddInputs(set.Files, model.Files, Field(node, "files"), node);
            var with = Field(node, "with");
            for (var item = 0; item < (model.With?.Count ?? 0); item++) set.With.Add((model.With![item], Start(Item(with, item), node)));
            if (Field(node, "parameters") is { Kind: GesDocumentNodeKind.Map } parameters)
                for (var item = 0; item < parameters.Labels.Length; item++)
                {
                    var value = parameters.Children[item];
                    var literal = value.Kind == GesDocumentNodeKind.Number ? LiteralText(value.Start) : null;
                    set.Parameters.Add((parameters.Labels[item], literal, KindName(value), value.Start));
                }
            Sets.Add(set);
        }

        var stepList = Field(Root, "steps");
        for (var index = 0; index < Model.Steps.Count; index++)
        {
            var node = Item(stepList, index);
            var model = Model.Steps[index];
            var (kind, name, common) = model switch
            {
                GesBuild_Step.GesBuild_Generate { Value: var value } => ("generate", value.Name, (IGesBuild_StepCommon)value),
                GesBuild_Step.GesBuild_Layout { Value: var value } => ("layout", value.Name, value),
                GesBuild_Step.GesBuild_Hash { Value: var value } => ("hash", value.Name, value),
                GesBuild_Step.GesBuild_Schemas { Value: var value } => ("schemas", value.Name, value),
                GesBuild_Step.GesBuild_Documents { Value: var value } => ("documents", value.Name, value),
                GesBuild_Step.GesBuild_Scripts { Value: var value } => ("scripts", value.Name, value),
                GesBuild_Step.GesBuild_Compile { Value: var value } => ("compile", value.Name, value),
                GesBuild_Step.GesBuild_Export { Value: var value } => ("export", value.Name, value),
                GesBuild_Step.GesBuild_Run { Value: var value } => ("run", value.Name, value),
                GesBuild_Step.GesBuild_Copy { Value: var value } => ("copy", value.Name, value),
                _ => throw new InvalidOperationException("Unknown step kind.")
            };
            var step = new Step(index, kind, name, node?.Start ?? 0, model, node) { Common = common };
            step.Systems = common.Systems?.ConvertAll(system => system.ToString().ToLowerInvariant());
            switch (model)
            {
                case GesBuild_Step.GesBuild_Generate { Value: var value }:
                    SetOf(step, value.Set);
                    if (value.Output is not null) step.Outputs.Add(new Output(BuildGlob.Normalize(value.Output), false, Start(Field(node, "output"), node)));
                    if (value.Folder is not null) step.Outputs.Add(new Output(BuildGlob.Normalize(value.Folder), true, Start(Field(node, "folder"), node)));
                    break;
                case GesBuild_Step.GesBuild_Layout { Value: var value }:
                    SetOf(step, value.Set);
                    step.Outputs.Add(new Output(BuildGlob.Normalize(value.Output), false, Start(Field(node, "output"), node)));
                    break;
                case GesBuild_Step.GesBuild_Hash { Value: var value }:
                    SetOf(step, value.Set);
                    step.Outputs.Add(new Output(BuildGlob.Normalize(value.Output), false, Start(Field(node, "output"), node)));
                    break;
                case GesBuild_Step.GesBuild_Schemas { Value: var value }:
                    SetOf(step, value.Set);
                    break;
                case GesBuild_Step.GesBuild_Documents { Value: var value }:
                    SetOf(step, value.Set);
                    FilesOf(step, value);
                    break;
                case GesBuild_Step.GesBuild_Scripts { Value: var value }:
                    SetOf(step, value.Set);
                    FilesOf(step, value);
                    break;
                case GesBuild_Step.GesBuild_Compile { Value: var value }:
                    SetOf(step, value.Set);
                    FilesOf(step, value);
                    if (value.Output is not null) step.Outputs.Add(new Output(BuildGlob.Normalize(value.Output), false, Start(Field(node, "output"), node)));
                    if (value.Folder is not null) step.Outputs.Add(new Output(BuildGlob.Normalize(value.Folder), true, Start(Field(node, "folder"), node)));
                    break;
                case GesBuild_Step.GesBuild_Export { Value: var value }:
                    SetOf(step, value.Set);
                    FilesOf(step, value);
                    step.Outputs.Add(new Output(BuildGlob.Normalize(value.Output), false, Start(Field(node, "output"), node)));
                    break;
            }
            Steps.Add(step);
        }

        var targetList = Field(Root, "targets");
        for (var index = 0; index < (Model.Targets?.Count ?? 0); index++)
        {
            var model = Model.Targets![index];
            var node = Item(targetList, index);
            var target = new Target(model.Name, Start(Field(node, "name"), node));
            var members = Field(node, "members");
            for (var item = 0; item < (model.Members?.Count ?? 0); item++) target.Members.Add((model.Members![item], Start(Item(members, item), node)));
            var includes = Field(node, "includes");
            for (var item = 0; item < (model.Includes?.Count ?? 0); item++) target.Includes.Add((model.Includes![item], Start(Item(includes, item), node)));
            Targets.Add(target);
        }

        void SetOf(Step step, string? set)
        {
            step.Set = set;
            step.SetOffset = Start(Field(step.Node, "set"), step.Node);
        }

        void FilesOf(Step step, IGesBuild_Files files)
        {
            var node = Field(step.Node, "files");
            step.FilesOffset = Start(node, step.Node);
            AddInputs(step.Files, files.Files, node, step.Node);
            if (files.Exclude is not null) step.Exclude.AddRange(files.Exclude);
        }
    }

    private static void AddInputs(List<Input> inputs, List<GesBuild_Input>? models, GesDocumentNode? list, GesDocumentNode? owner)
    {
        for (var index = 0; index < (models?.Count ?? 0); index++)
        {
            var offset = Start(Item(list, index), owner);
            inputs.Add(models![index] switch
            {
                GesBuild_Input.Text text => new Input(text.Value, false, offset),
                GesBuild_Input.GesBuild_Optional optional => new Input(optional.Value.Optional, true, offset),
                _ => throw new InvalidOperationException("Unknown input.")
            });
        }
    }

    // The literal of a number as written: from its start to the next separator, space or comment.
    private string LiteralText(int start)
    {
        var end = start;
        while (end < Text.Length && Text[end] is not (',' or ']' or '}' or ')' or ' ' or '\t' or '\r' or '\n') && !(Text[end] == '/' && end + 1 < Text.Length && Text[end + 1] == '/')) end++;
        return Text[start..end];
    }

    // What a parameter value is when it is no number, for build.parameterType.
    private static string KindName(GesDocumentNode node) => node.Kind switch
    {
        GesDocumentNodeKind.Text => "a Text",
        GesDocumentNodeKind.Boolean => "a Boolean",
        GesDocumentNodeKind.Tag => "a Tag",
        GesDocumentNodeKind.List => "a List",
        GesDocumentNodeKind.Map => "a Map",
        GesDocumentNodeKind.Nothing => "nothing",
        _ => "no number"
    };

    // A field of a record entry, written as a Map or a block: its key value is the block's positional value and its body
    // field the block body.
    internal static GesDocumentNode? Field(GesDocumentNode? node, string name)
    {
        if (node is null) return null;
        if (node.Kind is not (GesDocumentNodeKind.Map or GesDocumentNodeKind.Block)) return null;
        var index = Array.IndexOf(node.Labels, name);
        if (index >= 0) return node.Children[index];
        if (node.Kind != GesDocumentNodeKind.Block) return null;
        if (name == "name") return node.Positional;
        return name is "members" or "processes" ? node.Body : null;
    }

    internal static GesDocumentNode? Item(GesDocumentNode? list, int index)
        => list is { Kind: GesDocumentNodeKind.List } && index < list.Children.Length ? list.Children[index] : null;

    // The position of a value, or of its entry when the value is not written.
    internal static int Start(GesDocumentNode? node, GesDocumentNode? owner) => node?.Start ?? owner?.Start ?? 0;

    private void Error(int offset, string code, string message) => Diagnostics.Add(new Diagnostic(offset, code, message));

    private void Validate()
    {
        foreach (var target in Targets)
            if (FindStep(target.Name) is { } step)
                Error(target.Offset, "build.duplicateName", $"'{target.Name}' names the step {step.Title} and a target; steps and targets share one name space.");
        var variables = Field(Root, "variables");
        for (var index = 0; index < (Model.Variables?.Count ?? 0); index++)
        {
            var name = Model.Variables![index].Name;
            if (name is "system" or "architecture" or "exe" or "root")
                Error(Start(Field(Item(variables, index), "name"), Item(variables, index)), "build.duplicateName", $"'{name}' is a built-in variable.");
        }
        ValidateLaunches();
        foreach (var step in Steps) ValidateStep(step);
        AddImplicitEdges();
        FindCycles();
        FindSetCycles();
        FindTargetCycles();
        FindOutputConflicts();
    }

    private void ValidateLaunches()
    {
        var list = Field(Root, "launches");
        for (var index = 0; index < (Model.Launches?.Count ?? 0); index++)
        {
            var launch = Model.Launches![index];
            var node = Item(list, index);
            var parameters = Field(node, "parameters");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var item = 0; item < (launch.Parameters?.Count ?? 0); item++)
            {
                var name = launch.Parameters![item].Name;
                var offset = Start(Field(Item(parameters, item), "name"), Item(parameters, item));
                if (name is "no-build" or "watch" or "help") Error(offset, "build.duplicateName", $"'{name}' is an option of ges launch.");
                else if (!seen.Add(name)) Error(offset, "build.duplicateName", $"The launch {launch.Name} declares the parameter '{name}' twice.");
            }
            var processes = Field(node, "processes");
            seen.Clear();
            for (var item = 0; item < launch.Processes.Count; item++)
            {
                var name = launch.Processes[item].Name;
                if (!seen.Add(name))
                    Error(Start(Field(Item(processes, item), "name"), Item(processes, item)), "build.duplicateName", $"The launch {launch.Name} declares the process '{name}' twice.");
            }
        }
    }

    private void ValidateStep(Step step)
    {
        var node = step.Node;
        var after = Field(node, "after");
        for (var index = 0; index < (step.Common.After?.Count ?? 0); index++) Depend(step, step.Common.After![index], Start(Item(after, index), node));
        switch (step.Model)
        {
            case GesBuild_Step.GesBuild_Generate { Value: var generate }:
                ValidateGenerate(step, generate);
                break;
            case GesBuild_Step.GesBuild_Layout { Value: var layout }:
                Selection(step, layout);
                break;
            case GesBuild_Step.GesBuild_Compile { Value: var compile }:
                if (compile.Together && compile.Output is null) Error(step.Offset, "build.invalidStep", $"{step.Title} compiles one Program with together; give output.");
                else if (compile.Together && compile.Folder is not null) Error(Start(Field(node, "folder"), node), "build.invalidStep", $"{step.Title} compiles one Program with together into output, not into a folder.");
                else if (!compile.Together && compile.Folder is null) Error(step.Offset, "build.invalidStep", $"{step.Title} compiles one Program per file; give folder, or together with output.");
                else if (!compile.Together && compile.Output is not null) Error(Start(Field(node, "output"), node), "build.invalidStep", $"{step.Title} compiles one Program per file into folder; output needs together.");
                break;
        }
    }

    private void ValidateGenerate(Step step, GesBuild_Generate generate)
    {
        var node = step.Node;
        Selection(step, generate);
        var model = generate.Model is not null;
        if (generate.Output is null && generate.Folder is null) Error(step.Offset, "build.invalidStep", $"{step.Title} writes nowhere; give output or folder.");
        else if (generate.Output is not null && generate.Folder is not null) Error(Later(node, "output", "folder"), "build.invalidStep", $"{step.Title} gives both output and folder; give one of them.");
        if (generate.Split is not null && generate.Output is not null) Error(Start(Field(node, "split"), node), "build.invalidStep", $"{step.Title}: split divides the files of a folder, not output.");
        foreach (var (field, given) in new[] { ("documents", generate.Documents == true), ("stores", generate.Stores == true), ("bindings", generate.Bindings == true), ("useModels", generate.UseModels is not null) })
            if (given && !model) Error(Start(Field(node, field), node), "build.invalidStep", $"{step.Title}: {field} concerns model code and needs model.");
        foreach (var (field, given) in new[] { ("checkedExclusivity", generate.CheckedExclusivity == true), ("models", generate.Models is not null) })
            if (given && model) Error(Start(Field(node, field), node), "build.invalidStep", $"{step.Title}: {field} concerns wire code, not model.");
        foreach (var (field, given) in new[] { ("extendNamespace", generate.ExtendNamespace is not null), ("imports", generate.Imports is not null) })
            if (given && generate.Language != GesBuild_Language.Swift) Error(Start(Field(node, field), node), "build.invalidStep", $"{step.Title}: {field} concerns Swift.");
        if (generate.SchemaSet is not null && generate.UseSchemas is not null) Error(Later(node, "schemaSet", "useSchemas"), "build.invalidStep", $"{step.Title} gives both schemaSet and useSchemas; give one of them.");
        if (generate.UseSchemas is { } useSchemas)
        {
            var offset = Start(Field(node, "useSchemas"), node);
            var other = FindStep(useSchemas)!;
            if (other.Model is not GesBuild_Step.GesBuild_Generate { Value: var schemas })
                Error(offset, "build.invalidReference", $"useSchemas names {other.Title}, which is no generate step.");
            else if (schemas.SchemaSet is null) Error(offset, "build.invalidReference", $"useSchemas names {other.Title}, which declares no schemaSet.");
            else if (schemas.Language != generate.Language) Error(offset, "build.invalidReference", $"useSchemas names {other.Title}, which generates {Language(schemas.Language)}, not {Language(generate.Language)}.");
            Depend(step, useSchemas, offset);
        }
        var useModels = Field(node, "useModels");
        for (var index = 0; index < (generate.UseModels?.Count ?? 0); index++)
        {
            var offset = Start(Item(useModels, index), node);
            var other = FindStep(generate.UseModels![index])!;
            if (index == 1) Error(offset, "build.invalidStep", $"{step.Title}: useModels names more than one step; schema generate uses the models of one model generation.");
            if (other.Model is not GesBuild_Step.GesBuild_Generate { Value: var models })
                Error(offset, "build.invalidReference", $"useModels names {other.Title}, which is no generate step.");
            else if (models.Model is null) Error(offset, "build.invalidReference", $"useModels names {other.Title}, which generates no model code.");
            else if (models.Language != generate.Language) Error(offset, "build.invalidReference", $"useModels names {other.Title}, which generates {Language(models.Language)}, not {Language(generate.Language)}.");
            Depend(step, other.Name, offset);
        }
    }

    internal static string Language(GesBuild_Language language) => language switch
    {
        GesBuild_Language.Csharp => "csharp",
        GesBuild_Language.Swift => "swift",
        _ => "typescript"
    };

    // Exactly one of roots, allRoots, wire and model.
    private void Selection(Step step, IGesBuild_RootSelection selection)
    {
        var given = new List<(string Field, int Offset)>();
        if (selection.Roots is not null) given.Add(("roots", Start(Field(step.Node, "roots"), step.Node)));
        if (selection.AllRoots == true) given.Add(("allRoots", Start(Field(step.Node, "allRoots"), step.Node)));
        if (selection.Wire is not null) given.Add(("wire", Start(Field(step.Node, "wire"), step.Node)));
        if (selection.Model is not null) given.Add(("model", Start(Field(step.Node, "model"), step.Node)));
        given.Sort((left, right) => left.Offset.CompareTo(right.Offset));
        if (given.Count == 0) Error(step.Offset, "build.invalidStep", $"{step.Title} selects no roots; give one of roots, allRoots, wire and model.");
        else if (given.Count > 1) Error(given[1].Offset, "build.invalidStep", $"{step.Title} gives both {given[0].Field} and {given[1].Field}; give one of roots, allRoots, wire and model.");
    }

    // The position of the later of two given fields.
    private static int Later(GesDocumentNode? node, string first, string second) => Math.Max(Start(Field(node, first), node), Start(Field(node, second), node));

    private void Depend(Step step, string name, int offset)
    {
        if (FindStep(name) is { } other) step.Dependencies.Add(new Edge(other.Index, offset));
    }

    // A step depends on every other step that writes a file one of its inputs matches: a source of its set or of a set that
    // set builds on, or an entry of its files.
    private void AddImplicitEdges()
    {
        foreach (var step in Steps)
        {
            var inputs = new List<Input>();
            if (step.Set is not null) inputs.AddRange(SetInputs(step.Set));
            inputs.AddRange(step.Files);
            foreach (var other in Steps)
            {
                if (other == step || step.Dependencies.Exists(edge => edge.Step == other.Index)) continue;
                foreach (var input in inputs)
                {
                    var pattern = BuildGlob.Normalize(input.Pattern);
                    if (!other.Outputs.Exists(output => output.Folder ? BuildGlob.MatchesBelow(pattern, output.Path) : BuildGlob.Matches(pattern, output.Path))) continue;
                    step.Dependencies.Add(new Edge(other.Index, input.Offset));
                    break;
                }
            }
        }
    }

    // The sources of a set: those of the sets it builds on, first, then its own, each entry once.
    internal List<Input> SetInputs(string name)
    {
        var inputs = new List<Input>();
        Visit(name, []);
        return inputs;

        void Visit(string current, HashSet<string> visiting)
        {
            if (FindSet(current) is not { } set || !visiting.Add(current)) return;
            foreach (var (with, _) in set.With) Visit(with, visiting);
            foreach (var input in set.Files)
                if (!inputs.Exists(other => other.Pattern == input.Pattern)) inputs.Add(input);
        }
    }

    // Reports each reference that closes a cycle of step dependencies: the back edges of a depth-first search in file order.
    private void FindCycles()
    {
        var state = new int[Steps.Count];
        var stack = new List<int>();
        foreach (var step in Steps) Visit(step.Index);

        void Visit(int index)
        {
            if (state[index] != 0) return;
            state[index] = 1;
            stack.Add(index);
            foreach (var edge in Steps[index].Dependencies)
            {
                if (state[edge.Step] == 1)
                {
                    var names = stack.GetRange(stack.IndexOf(edge.Step), stack.Count - stack.IndexOf(edge.Step)).ConvertAll(step => Steps[step].Name);
                    Error(edge.Offset, "build.cycle", names.Count == 1 ? $"The step {names[0]} depends on itself." : $"The steps {Join([.. names, names[0]])} depend on each other.");
                }
                else Visit(edge.Step);
            }
            stack.RemoveAt(stack.Count - 1);
            state[index] = 2;
        }
    }

    private void FindSetCycles()
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        foreach (var set in Sets) Visit(set);

        void Visit(Set set)
        {
            if (state.ContainsKey(set.Name)) return;
            state[set.Name] = 1;
            stack.Add(set.Name);
            foreach (var (name, offset) in set.With)
            {
                if (state.TryGetValue(name, out var current) && current == 1)
                {
                    var names = stack.GetRange(stack.IndexOf(name), stack.Count - stack.IndexOf(name));
                    Error(offset, "build.cycle", names.Count == 1 ? $"The set {name} builds on itself." : $"The sets {Join([.. names, name])} build on each other.");
                }
                else if (FindSet(name) is { } other) Visit(other);
            }
            stack.RemoveAt(stack.Count - 1);
            state[set.Name] = 2;
        }
    }

    private void FindTargetCycles()
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        foreach (var target in Targets) Visit(target);

        void Visit(Target target)
        {
            if (state.ContainsKey(target.Name)) return;
            state[target.Name] = 1;
            stack.Add(target.Name);
            foreach (var (name, offset) in target.Includes)
            {
                if (state.TryGetValue(name, out var current) && current == 1)
                {
                    var names = stack.GetRange(stack.IndexOf(name), stack.Count - stack.IndexOf(name));
                    Error(offset, "build.cycle", names.Count == 1 ? $"The target {name} includes itself." : $"The targets {Join([.. names, name])} include each other.");
                }
                else if (FindTarget(name) is { } other) Visit(other);
            }
            stack.RemoveAt(stack.Count - 1);
            state[target.Name] = 2;
        }
    }

    // Two CLI steps may not write the same file, and no step may write into a folder that another step owns.
    private void FindOutputConflicts()
    {
        for (var later = 0; later < Steps.Count; later++)
            foreach (var output in Steps[later].Outputs)
                if (OutputConflict(later, output) is { } message) Error(output.Offset, "build.outputConflict", message);
    }

    private string? OutputConflict(int later, Output output)
    {
        for (var earlier = 0; earlier < later; earlier++)
            foreach (var other in Steps[earlier].Outputs)
            {
                if (output.Path == other.Path) return $"{Steps[later].Title} writes '{output.Path}', which {Steps[earlier].Title} writes too.";
                if (other.Folder && BuildGlob.IsWithin(output.Path, other.Path)) return $"{Steps[later].Title} writes '{output.Path}' into the folder of {Steps[earlier].Title}.";
                if (output.Folder && BuildGlob.IsWithin(other.Path, output.Path)) return $"The folder '{output.Path}' of {Steps[later].Title} holds '{other.Path}', which {Steps[earlier].Title} writes.";
            }
        return null;
    }

    // Names joined as `a, b and c`.
    internal static string Join(IReadOnlyList<string> names)
        => names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
}
