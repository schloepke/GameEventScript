// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using System.Text;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A checked build file (specs/Build.md): the typed model that the generated GesBuild code reads, the document's node
// tree that gives every value its position, and the steps, sets and targets with their references, their texts and paths
// with the variables they name replaced. Validate reports what the schema cannot state: names shared by steps and
// targets, unknown variables, the fields each step kind needs, references, cycles, overlapping outputs and unsafe cleans.
internal sealed class BuildFile
{
    internal readonly record struct Diagnostic(int Offset, string Code, string Message);

    // A file-list entry: a pattern, whether it may match nothing, and its position.
    internal readonly record struct Input(string Pattern, bool Optional, int Offset);

    // A file or folder a step writes, normalized, with its position. A run step only declares what its program writes: a
    // pattern counts as the folder before its first wildcard, and the declaration orders the build without owning the path.
    internal readonly record struct Output(string Path, bool Folder, int Offset, bool Declared = false);

    // A variable that names no value on this system, at the text that names it.
    internal readonly record struct Missing(string Name, int Offset);

    // A text of a run step with its position.
    internal readonly record struct Text(string Value, int Offset);

    // Where variables take their values besides the build file: --set, the environment and build.local.gesd.
    internal sealed class VariableSources(IReadOnlyDictionary<string, string> set, IReadOnlyDictionary<string, string> local, Func<string, string?> environment)
    {
        internal IReadOnlyDictionary<string, string> Set { get; } = set;

        internal IReadOnlyDictionary<string, string> Local { get; } = local;

        internal Func<string, string?> Environment { get; } = environment;
    }

    // A dependency on another step, at the reference or input that states it.
    internal readonly record struct Edge(int Step, int Offset);

    internal sealed class Step(int index, string kind, string name, int offset, GesBuild_Step model, GesDocumentNode? node)
    {
        internal int Index { get; } = index;

        // The head word: generate, layout, hash, schemas, documents, scripts, compile, export, run, copy or headers.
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

        // What a scripts or compile step imports for every source and lets its sources import, or null without the field.
        internal List<Text>? Imports { get; set; }

        internal List<Text>? Open { get; set; }

        // How a scripts or compile step judges messages, or null without the field.
        internal GesBuild_Messages? Messages { get; set; }

        internal List<Output> Outputs { get; } = [];

        internal List<Edge> Dependencies { get; } = [];

        // The variables without a value that the step's texts name.
        internal List<Missing> Missing { get; } = [];

        // The file a step writes and the folder it writes into, normalized, with variables replaced.
        internal string? OutputPath { get; set; }

        internal string? FolderPath { get; set; }

        // A run step: the program, its arguments, working directory (normalized, null for the build file's) and environment.
        internal Text Program { get; set; }

        internal List<Text> Arguments { get; } = [];

        internal string? WorkingDirectory { get; set; }

        internal List<Text> Environment { get; } = [];

        // A run step's outputs as written, normalized, for its key.
        internal List<string> OutputPatterns { get; } = [];

        // A copy step: the directory below which each file keeps its path (normalized), or null for its pattern's.
        internal string? Base { get; set; }

        // A headers step: the lines that each file holds.
        internal List<Text> Lines { get; } = [];

        // `kind name`, as step lines name a step.
        internal string Title => Kind + " " + Name;

        // Whether the step runs on this system.
        internal bool RunsHere => Systems is null || Systems.Contains(BuildFile.System);
    }

    internal sealed class Set(string name, int offset)
    {
        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal List<Input> Files { get; } = [];

        internal List<(string Name, int Offset)> With { get; } = [];

        // The entries of `parameters`: the name, the literal as written (null when the value is no number) and its position.
        internal List<(string Name, string? Literal, string Kind, int Offset)> Parameters { get; } = [];

        // The variables without a value that the patterns of its files name.
        internal List<Missing> Missing { get; } = [];
    }

    internal sealed class Target(string name, int offset)
    {
        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal List<(string Name, int Offset)> Members { get; } = [];

        internal List<(string Name, int Offset)> Includes { get; } = [];
    }

    // A launch (specs/Build.md#launches): its parameters and processes, whose texts `ges launch` expands with the parameter
    // values it is given.
    internal sealed class Launch(string name, int offset, GesBuild_Launch model)
    {
        internal string Name { get; } = name;

        internal int Offset { get; } = offset;

        internal GesBuild_Launch Model { get; } = model;

        internal List<LaunchParameter> Parameters { get; } = [];

        internal List<Process> Processes { get; } = [];
    }

    // A parameter or flag of a launch with the positions of its texts, which name variables only.
    internal sealed class LaunchParameter(string name, bool flag, Text? @default, Text? value)
    {
        internal string Name { get; } = name;

        internal bool Flag { get; } = flag;

        internal Text? Default { get; } = @default;

        internal Text? Value { get; } = value;
    }

    // A process of a launch: its texts as written with their positions, and on which systems it runs.
    internal sealed class Process(string name, GesBuild_Process model, GesDocumentNode? node)
    {
        internal string Name { get; } = name;

        internal GesBuild_Process Model { get; } = model;

        internal GesDocumentNode? Node { get; } = node;

        internal List<string>? Systems { get; init; }

        internal Text Program { get; init; }

        internal List<Text> Arguments { get; } = [];

        internal Text? Directory { get; init; }

        internal List<Text> Environment { get; } = [];

        internal string Title => "process " + Name;

        internal bool RunsHere => Systems is null || Systems.Contains(BuildFile.System);
    }

    // The system this CLI runs on, as `systems` names it.
    internal static string System => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    // The architecture of this process in the spelling of .NET runtime identifiers: arm64 or x64.
    internal static string Architecture => RuntimeInformation.ProcessArchitecture switch
    {
        global::System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        global::System.Runtime.InteropServices.Architecture.X64 => "x64",
        var other => other.ToString().ToLowerInvariant()
    };

    // The names of the built-in variables, which no declaration may take.
    internal static readonly string[] BuiltinVariables = ["system", "architecture", "exe", "root"];

    // The value of each variable: the built-in ones and the declared ones that have a value here.
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    private BuildFile(string source, GesBuild model, GesDocumentNode root, string directory)
    {
        Source = source;
        Model = model;
        Root = root;
        Directory = directory;
    }

    // The text of the build file.
    internal string Source { get; }

    // The absolute directory of the build file.
    internal string Directory { get; }

    internal GesBuild Model { get; }

    internal GesDocumentNode Root { get; }

    internal List<Step> Steps { get; } = [];

    internal List<Set> Sets { get; } = [];

    internal List<Target> Targets { get; } = [];

    internal List<Launch> Launches { get; } = [];

    internal List<Diagnostic> Diagnostics { get; } = [];

    // Reads a checked build file in its directory; the document check has passed, so reading the model and the tree succeeds.
    internal static BuildFile Read(string text, string directory, VariableSources sources)
    {
        var model = GesBuild.FromDocument(text);
        var root = GesDocumentReader.Read(text, names: true).Root!;
        var file = new BuildFile(text, model, root, directory);
        file.Bind(sources);
        file.Collect();
        file.Validate();
        return file;
    }

    // The 1-based line and column of an offset of the text.
    internal (int Line, int Column) Location(int offset) => GesDocumentSyntax.Location(Source, offset);

    internal GesBuild_Variable? FindVariable(string name) => Model.Variables?.Find(variable => variable.Name == name);

    // The value of each variable, the first found: --set, the environment variable it names (a blank one counts as unset),
    // build.local.gesd, its value for this system, its default. Built-in ones cannot be set.
    private void Bind(VariableSources sources)
    {
        _values["system"] = System;
        _values["architecture"] = Architecture;
        _values["exe"] = OperatingSystem.IsWindows() ? ".exe" : "";
        _values["root"] = Directory.Replace('\\', '/');
        foreach (var variable in Model.Variables ?? [])
        {
            if (BuiltinVariables.Contains(variable.Name)) continue;
            var value = sources.Set.TryGetValue(variable.Name, out var set) ? set
                : variable.Environment is { } environment && sources.Environment(environment) is { } fromEnvironment && !string.IsNullOrWhiteSpace(fromEnvironment) ? fromEnvironment
                : sources.Local.TryGetValue(variable.Name, out var local) ? local
                : System switch { "macos" => variable.Macos, "windows" => variable.Windows, _ => variable.Linux } ?? variable.Default;
            if (value is not null) _values[variable.Name] = value;
        }
    }

    // A text with each `{name}` replaced by the variable's value and `{{` and `}}` by one brace. An unknown name is
    // build.unknownVariable at the text; a known one without a value stays as written and is added to missing. Launch
    // texts also know the launch's parameters: a parameter with a value is replaced by it, one without (validation) stays.
    private string Expand(string text, int offset, List<Missing>? missing, IReadOnlyDictionary<string, string?>? parameters = null)
    {
        if (text.IndexOfAny(['{', '}']) < 0) return text;
        var builder = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if ((c == '{' || c == '}') && index + 1 < text.Length && text[index + 1] == c)
            {
                builder.Append(c);
                index++;
                continue;
            }
            var close = c == '{' ? text.IndexOf('}', index + 1) : -1;
            if (close < 0 || !IsVariableName(text.AsSpan(index + 1, close - index - 1)))
            {
                builder.Append(c);
                continue;
            }
            var name = text[(index + 1)..close];
            if (_values.TryGetValue(name, out var value)) builder.Append(value);
            else if (parameters is not null && parameters.TryGetValue(name, out var parameter))
            {
                if (parameter is null) builder.Append(text, index, close - index + 1);
                else builder.Append(parameter);
            }
            else
            {
                builder.Append(text, index, close - index + 1);
                if (FindVariable(name) is null) Error(offset, "build.unknownVariable", $"'{name}' names no variable; declare it under variables.");
                else if (missing is not null && !missing.Contains(new Missing(name, offset))) missing.Add(new Missing(name, offset));
            }
            index = close;
        }
        return builder.ToString();
    }

    // Whether a text between braces is a variable name: letters, digits, `_` and `-`.
    private static bool IsVariableName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty) return false;
        foreach (var c in name)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) return false;
        return true;
    }

    // A text of a launch with the variables and the given parameter values replaced; variables without a value are added to
    // missing. A parameter text (null parameters) names variables only.
    internal string ExpandLaunch(Text text, IReadOnlyDictionary<string, string?>? parameters, List<Missing> missing)
        => Expand(text.Value, text.Offset, missing, parameters);

    internal Step? FindStep(string name) => Steps.Find(step => step.Name == name);

    internal Launch? FindLaunch(string name) => Launches.Find(launch => launch.Name == name);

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
            AddInputs(set.Files, model.Files, Field(node, "files"), node, set.Missing);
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
                GesBuild_Step.GesBuild_Headers { Value: var value } => ("headers", value.Name, value),
                _ => throw new InvalidOperationException("Unknown step kind.")
            };
            var step = new Step(index, kind, name, node?.Start ?? 0, model, node) { Common = common };
            step.Systems = common.Systems?.ConvertAll(system => system.ToString().ToLowerInvariant());
            switch (model)
            {
                case GesBuild_Step.GesBuild_Generate { Value: var value }:
                    SetOf(step, value.Set);
                    OutputOf(step, value.Output);
                    FolderOf(step, value.Folder);
                    break;
                case GesBuild_Step.GesBuild_Layout { Value: var value }:
                    SetOf(step, value.Set);
                    OutputOf(step, value.Output);
                    break;
                case GesBuild_Step.GesBuild_Hash { Value: var value }:
                    SetOf(step, value.Set);
                    OutputOf(step, value.Output);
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
                    ImportsOf(step, value);
                    FilesOf(step, value);
                    break;
                case GesBuild_Step.GesBuild_Compile { Value: var value }:
                    SetOf(step, value.Set);
                    ImportsOf(step, value);
                    FilesOf(step, value);
                    OutputOf(step, value.Output);
                    FolderOf(step, value.Folder);
                    break;
                case GesBuild_Step.GesBuild_Export { Value: var value }:
                    SetOf(step, value.Set);
                    FilesOf(step, value);
                    OutputOf(step, value.Output);
                    break;
                case GesBuild_Step.GesBuild_Run { Value: var value }:
                {
                    step.Program = new Text(Expand(value.Program, Start(Field(node, "program"), node), step.Missing), Start(Field(node, "program"), node));
                    step.Arguments.AddRange(Texts(value.Arguments, Field(node, "arguments"), node, step.Missing));
                    step.Environment.AddRange(Texts(value.Environment, Field(node, "environment"), node, step.Missing));
                    if (value.Directory is not null)
                        step.WorkingDirectory = BuildGlob.Normalize(Expand(value.Directory, Start(Field(node, "directory"), node), step.Missing));
                    step.FilesOffset = Start(Field(node, "inputs"), node);
                    AddInputs(step.Files, value.Inputs, Field(node, "inputs"), node, step.Missing);
                    foreach (var output in Texts(value.Outputs, Field(node, "outputs"), node, step.Missing))
                    {
                        var path = BuildGlob.Normalize(output.Value);
                        step.OutputPatterns.Add(path);
                        step.Outputs.Add(BuildGlob.HasWildcard(path)
                            ? new Output(BuildGlob.LiteralBase(path), true, output.Offset, Declared: true)
                            : new Output(path, false, output.Offset, Declared: true));
                    }
                    break;
                }
                case GesBuild_Step.GesBuild_Copy { Value: var value }:
                    FilesOf(step, value);
                    if (value.Base is not null) step.Base = BuildGlob.Normalize(Expand(value.Base, Start(Field(node, "base"), node), step.Missing));
                    FolderOf(step, value.Folder);
                    break;
                case GesBuild_Step.GesBuild_Headers { Value: var value }:
                    FilesOf(step, value);
                    step.Lines.AddRange(Texts(value.Lines, Field(node, "lines"), node, step.Missing));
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

        void ImportsOf(Step step, IGesBuild_Imports imports)
        {
            if (imports.Imports is not null) step.Imports = Texts(imports.Imports, Field(step.Node, "imports"), step.Node, step.Missing);
            step.Messages = imports.Messages;
            if (imports.Open is not null) step.Open = Texts(imports.Open, Field(step.Node, "open"), step.Node, step.Missing);
        }

        void FilesOf(Step step, IGesBuild_Files files)
        {
            var node = Field(step.Node, "files");
            step.FilesOffset = Start(node, step.Node);
            AddInputs(step.Files, files.Files, node, step.Node, step.Missing);
            foreach (var exclude in Texts(files.Exclude, Field(step.Node, "exclude"), step.Node, step.Missing)) step.Exclude.Add(exclude.Value);
        }

        void OutputOf(Step step, string? output)
        {
            if (output is null) return;
            var offset = Start(Field(step.Node, "output"), step.Node);
            step.OutputPath = BuildGlob.Normalize(Expand(output, offset, step.Missing));
            step.Outputs.Add(new Output(step.OutputPath, false, offset));
        }

        void FolderOf(Step step, string? folder)
        {
            if (folder is null) return;
            var offset = Start(Field(step.Node, "folder"), step.Node);
            step.FolderPath = BuildGlob.Normalize(Expand(folder, offset, step.Missing));
            step.Outputs.Add(new Output(step.FolderPath, true, offset));
        }
    }

    // The texts of a list with their positions and variables replaced.
    private List<Text> Texts(List<string>? values, GesDocumentNode? list, GesDocumentNode? owner, List<Missing>? missing)
    {
        var texts = new List<Text>();
        for (var index = 0; index < (values?.Count ?? 0); index++)
        {
            var offset = Start(Item(list, index), owner);
            texts.Add(new Text(Expand(values![index], offset, missing), offset));
        }
        return texts;
    }

    private void AddInputs(List<Input> inputs, List<GesBuild_Input>? models, GesDocumentNode? list, GesDocumentNode? owner, List<Missing> missing)
    {
        for (var index = 0; index < (models?.Count ?? 0); index++)
        {
            var offset = Start(Item(list, index), owner);
            inputs.Add(models![index] switch
            {
                GesBuild_Input.Text text => new Input(Expand(text.Value, offset, missing), false, offset),
                GesBuild_Input.GesBuild_Optional optional => new Input(Expand(optional.Value.Optional, offset, missing), true, offset),
                _ => throw new InvalidOperationException("Unknown input.")
            });
        }
    }

    // The literal of a number as written: from its start to the next separator, space or comment.
    private string LiteralText(int start)
    {
        var end = start;
        while (end < Source.Length && Source[end] is not (',' or ']' or '}' or ')' or ' ' or '\t' or '\r' or '\n') && !(Source[end] == '/' && end + 1 < Source.Length && Source[end + 1] == '/')) end++;
        return Source[start..end];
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
            if (BuiltinVariables.Contains(name))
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

    // Collects the launches and reports what their schema cannot state: parameters named like an option of `ges launch` or
    // a variable, or declared twice; a flag without the value it inserts, a flag with a default, a parameter with a value;
    // processes declared twice or more than one taking the rest; unknown names in their texts and environment entries
    // not written NAME=value. Parameter texts name variables only, process texts also the launch's parameters.
    private void ValidateLaunches()
    {
        var list = Field(Root, "launches");
        for (var index = 0; index < (Model.Launches?.Count ?? 0); index++)
        {
            var model = Model.Launches![index];
            var node = Item(list, index);
            var launch = new Launch(model.Name, Start(Field(node, "name"), node), model);
            var parameters = Field(node, "parameters");
            var names = new Dictionary<string, string?>(StringComparer.Ordinal);
            for (var item = 0; item < (model.Parameters?.Count ?? 0); item++)
            {
                var parameter = model.Parameters![item];
                var entry = Item(parameters, item);
                var offset = Start(Field(entry, "name"), entry);
                var name = parameter.Name;
                if (LaunchOptions.Contains(name)) Error(offset, "build.duplicateName", $"'{name}' is an option of ges launch.");
                else if (BuiltinVariables.Contains(name) || FindVariable(name) is not null)
                    Error(offset, "build.duplicateName", $"'{name}' names a variable; a parameter of the launch {model.Name} takes a name of its own.");
                else if (!names.TryAdd(name, null)) Error(offset, "build.duplicateName", $"The launch {model.Name} declares the parameter '{name}' twice.");
                var flag = parameter.Kind == GesBuild_LaunchParameter.KindTag.Flag;
                if (flag && parameter.Default is not null) Error(Start(Field(entry, "default"), entry), "build.invalidStep", $"The flag {name} of the launch {model.Name} takes a value, not a default.");
                else if (flag && parameter.Value is null) Error(offset, "build.invalidStep", $"The flag {name} of the launch {model.Name} gives no value; give the text it inserts.");
                else if (!flag && parameter.Value is not null) Error(Start(Field(entry, "value"), entry), "build.invalidStep", $"The parameter {name} of the launch {model.Name} takes a default, not a value; a flag inserts a value.");
                var @default = parameter.Default is null ? (Text?)null : new Text(parameter.Default, Start(Field(entry, "default"), entry));
                var value = parameter.Value is null ? (Text?)null : new Text(parameter.Value, Start(Field(entry, "value"), entry));
                foreach (var text in new[] { @default, value })
                    if (text is { } written) Expand(written.Value, written.Offset, null);
                launch.Parameters.Add(new LaunchParameter(name, flag, @default, value));
            }
            var processes = Field(node, "processes");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string? rest = null;
            for (var item = 0; item < model.Processes.Count; item++)
            {
                var process = model.Processes[item];
                var entry = Item(processes, item);
                if (!seen.Add(process.Name))
                    Error(Start(Field(entry, "name"), entry), "build.duplicateName", $"The launch {model.Name} declares the process '{process.Name}' twice.");
                if (process.Rest && rest is not null)
                    Error(Start(Field(entry, "rest"), entry), "build.invalidStep", $"The launch {model.Name} gives the rest of the command line to {rest} and {process.Name}; mark one process.");
                else if (process.Rest) rest = process.Name;
                var program = new Text(process.Program, Start(Field(entry, "program"), entry));
                Expand(program.Value, program.Offset, null, names);
                Text? directory = process.Directory is null ? null : new Text(process.Directory, Start(Field(entry, "directory"), entry));
                if (directory is { } written) Expand(written.Value, written.Offset, null, names);
                var collected = new Process(process.Name, process, entry)
                {
                    Systems = process.Systems?.ConvertAll(system => system.ToString().ToLowerInvariant()),
                    Program = program,
                    Directory = directory
                };
                collected.Arguments.AddRange(Written(process.Arguments, Field(entry, "arguments"), entry));
                collected.Environment.AddRange(Written(process.Environment, Field(entry, "environment"), entry));
                foreach (var argument in collected.Arguments) Expand(argument.Value, argument.Offset, null, names);
                foreach (var environment in collected.Environment)
                    EnvironmentEntry(new Text(Expand(environment.Value, environment.Offset, null, names), environment.Offset), $"The process {process.Name} of the launch {model.Name}");
                launch.Processes.Add(collected);
            }
            Launches.Add(launch);
        }
    }

    // The options of `ges launch`, which no launch parameter may take as its name.
    internal static readonly string[] LaunchOptions = ["no-build", "watch", "help", "set", "plan", "force"];

    // The texts of a list as written, with their positions.
    private static List<Text> Written(List<string>? values, GesDocumentNode? list, GesDocumentNode? owner)
    {
        var texts = new List<Text>();
        for (var index = 0; index < (values?.Count ?? 0); index++) texts.Add(new Text(values![index], Start(Item(list, index), owner)));
        return texts;
    }

    private void ValidateStep(Step step)
    {
        var node = step.Node;
        var after = Field(node, "after");
        for (var index = 0; index < (step.Common.After?.Count ?? 0); index++) Depend(step, step.Common.After![index], Start(Item(after, index), node));
        ImportList(step, "imports", step.Imports);
        ImportList(step, "open", step.Open);
        switch (step.Model)
        {
            case GesBuild_Step.GesBuild_Generate { Value: var generate }:
                ValidateGenerate(step, generate);
                break;
            case GesBuild_Step.GesBuild_Layout { Value: var layout }:
                Selection(step, layout);
                break;
            case GesBuild_Step.GesBuild_Run:
                foreach (var entry in step.Environment) EnvironmentEntry(entry, step.Title);
                break;
            case GesBuild_Step.GesBuild_Copy { Value.Clean: true }:
            {
                var inside = BuildGlob.Relative(Directory, BuildGlob.Join(Directory, step.FolderPath!));
                var offset = Start(Field(node, "folder"), node);
                if (inside == ".") Error(offset, "build.unsafeClean", $"{step.Title} cleans the build file's directory itself; clean only a folder inside it.");
                else if (inside == ".." || inside.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(inside))
                    Error(offset, "build.unsafeClean", $"{step.Title} cleans '{step.FolderPath}', which is not inside the build file's directory.");
                break;
            }
            case GesBuild_Step.GesBuild_Headers { Value: var headers }:
                if (step.Lines.Count == 0) Error(Start(Field(node, "lines"), node), "build.invalidStep", $"{step.Title} looks for no lines; give those of the header.");
                foreach (var line in step.Lines)
                    if (string.IsNullOrWhiteSpace(line.Value)) Error(line.Offset, "build.invalidStep", $"{step.Title}: a header line is blank.");
                    else if (line.Value.IndexOfAny(['\n', '\r']) >= 0) Error(line.Offset, "build.invalidStep", $"{step.Title}: a header line has a line break; give each line as an entry of its own.");
                if (step.Lines.Count > headers.Within)
                    Error(Start(Field(node, "within") ?? Field(node, "lines"), node), "build.invalidStep", $"{step.Title} looks for {step.Lines.Count} lines within the first {headers.Within}; raise within.");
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
        foreach (var (field, given) in new[] { ("documents", generate.Documents == true), ("stores", generate.Stores == true), ("useModels", generate.UseModels is not null) })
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
            if (other.Model is not GesBuild_Step.GesBuild_Generate { Value: var models })
                Error(offset, "build.invalidReference", $"useModels names {other.Title}, which is no generate step.");
            else if (models.Model is null) Error(offset, "build.invalidReference", $"useModels names {other.Title}, which generates no model code.");
            else if (models.Language != generate.Language) Error(offset, "build.invalidReference", $"useModels names {other.Title}, which generates {Language(models.Language)}, not {Language(generate.Language)}.");
            Depend(step, other.Name, offset);
        }
    }

    // `imports` names declarations of the step's set or of a module of GES or the CLI, `open` limits what the set opens. Their spelling is the compiler's to check, except for texts that the options
    // of the commands would not take as an import.
    private void ImportList(Step step, string field, List<Text>? entries)
    {
        if (entries is null) return;
        if (step.Set is null && field == "open") Error(Start(Field(step.Node, field), step.Node), "build.invalidStep", $"{step.Title}: open limits what a set opens and needs set.");
        foreach (var entry in entries)
            if (string.IsNullOrWhiteSpace(entry.Value) || entry.Value.StartsWith('-'))
                Error(entry.Offset, "build.invalidStep", $"{step.Title}: the {field} entry '{entry.Value}' is no import.");
    }

    // An environment entry is written NAME=value.
    private void EnvironmentEntry(Text entry, string owner)
    {
        if (entry.Value.IndexOf('=') <= 0) Error(entry.Offset, "build.invalidStep", $"{owner}: the environment entry '{entry.Value}' is written NAME=value.");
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
    // set builds on, or an entry of its files. A headers step does not wait for what its exclude leaves out, so that a check of
    // `**/*.cs` does not build the project first.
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
                    if (!other.Outputs.Exists(output => (output.Folder ? BuildGlob.MatchesBelow(pattern, output.Path) : BuildGlob.Matches(pattern, output.Path))
                        && !(step.Kind == "headers" && step.Exclude.Exists(exclude => Covers(exclude, output))))) continue;
                    step.Dependencies.Add(new Edge(other.Index, input.Offset));
                    break;
                }
            }
        }
    }

    // Whether a pattern matches a file, or everything in a folder: then it ends in `**`, which also matches no directory.
    private static bool Covers(string pattern, Output output)
        => BuildGlob.Matches(pattern, output.Path) && (!output.Folder || BuildGlob.Segments(pattern) is [.., "**"]);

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

    // The set and the sets it builds on, those first.
    internal List<Set> SetChain(string name)
    {
        var chain = new List<Set>();
        Visit(name);
        return chain;

        void Visit(string current)
        {
            if (FindSet(current) is not { } set || chain.Contains(set)) return;
            foreach (var (with, _) in set.With) Visit(with);
            chain.Add(set);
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

    // Two steps may not write the same file, and no step may write into a folder that another step owns; copy steps may share
    // folders with each other, and what a run step declares is not checked.
    private void FindOutputConflicts()
    {
        for (var later = 0; later < Steps.Count; later++)
            foreach (var output in Steps[later].Outputs)
                if (OutputConflict(later, output) is { } message) Error(output.Offset, "build.outputConflict", message);
    }

    private string? OutputConflict(int later, Output output)
    {
        if (output.Declared) return null;
        for (var earlier = 0; earlier < later; earlier++)
            foreach (var other in Steps[earlier].Outputs)
            {
                if (other.Declared || (Steps[earlier].Kind == "copy" && Steps[later].Kind == "copy")) continue;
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
