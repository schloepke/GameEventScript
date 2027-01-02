// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// The per-machine file build.local.gesd beside a build file (specs/Build.md#variables): a document `:Schema(:GesBuild_Local)`
// whose `variables` Map gives declared variables a Text value on this machine. Projects keep it out of version control.
internal sealed class BuildLocal
{
    internal const string FileName = "build.local.gesd";

    private readonly string _display;
    private readonly string _text;
    private readonly List<(string Name, int Offset)> _names = [];
    private readonly List<BuildFile.Diagnostic> _diagnostics = [];

    private BuildLocal(string display, string text)
    {
        _display = display;
        _text = text;
    }

    // The value of each variable the file gives.
    internal Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    // Reads the file of a build file's directory, or none when it does not exist; null after adding its reading or document errors
    // to the findings.
    internal static BuildLocal? Read(ToolFiles files, string directory, string current, List<ToolFinding> findings)
    {
        var path = Path.Combine(directory, FileName);
        var display = BuildGlob.Relative(current, path);
        if (!files.Exists(path)) return new BuildLocal(display, "");
        if (BuildReading.Text(files, path, display, findings) is not { } text) return null;
        var errors = BuildReading.CheckDocument(display, text, "GesBuild_Local", static source => GesBuild_Local.FromDocument(source));
        findings.AddRange(errors);
        if (errors.Count > 0) return null;

        var local = new BuildLocal(display, text);
        var root = GesDocumentReader.Read(text, names: true).Root!;
        if (BuildFile.Field(root, "variables") is { Kind: GesDocumentNodeKind.Map } variables)
            for (var index = 0; index < variables.Labels.Length; index++)
            {
                var name = variables.Labels[index];
                var value = variables.Children[index];
                local._names.Add((name, variables.KeyOffsets.Length > index ? variables.KeyOffsets[index] : value.Start));
                if (value.Kind == GesDocumentNodeKind.Text) local.Values[name] = value.Name;
                else local._diagnostics.Add(new BuildFile.Diagnostic(value.Start, "build.variableType", $"The variable '{name}' takes a Text; write its value in quotes."));
            }
        return local;
    }

    // The names the build file declares no variable for and the values that are no Text, in file order.
    internal IEnumerable<ToolFinding> Findings(BuildFile file)
    {
        var diagnostics = new List<BuildFile.Diagnostic>(_diagnostics);
        foreach (var (name, offset) in _names)
            if (file.FindVariable(name) is null || BuildFile.BuiltinVariables.Contains(name))
                diagnostics.Add(new BuildFile.Diagnostic(offset, "build.unknownVariable", $"The build file declares no variable '{name}'."));
        return diagnostics.OrderBy(diagnostic => diagnostic.Offset).Select(diagnostic => ToolFinding.Of(diagnostic, _display, _text));
    }
}
