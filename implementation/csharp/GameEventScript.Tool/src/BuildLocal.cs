// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// The per-machine file build.local.gesd beside a build file (specs/Build.md#variables): a document `:Schema(:GesBuild_Local)`
// whose `variables` Map gives declared variables a Text value on this machine. Projects keep it out of version control.
internal sealed class BuildLocal
{
    internal const string FileName = "build.local.gesd";

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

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

    // Reads the file of a build file's directory, or none when it does not exist; null after printing a reading or document
    // error.
    internal static BuildLocal? Read(string directory, string current)
    {
        var path = Path.Combine(directory, FileName);
        var display = BuildGlob.Relative(current, path);
        if (!File.Exists(path)) return new BuildLocal(display, "");
        string text;
        try
        {
            text = StrictUtf8.GetString(File.ReadAllBytes(path));
        }
        catch (DecoderFallbackException exception)
        {
            Console.Error.WriteLine($"{display}: error cli.invalidEncoding: {exception.Message}");
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error cli.io: {exception.Message}");
            return null;
        }

        var header = ToolDocumentSchemas.Header(text);
        if (header.Kind == GesDocumentSchemaSyntax.Type && header.Name == "GesBuild_Local")
        {
            if (!ToolDocumentSchemas.Builtin.Check(display, text, header, GesDocumentLimits.Default)) return null;
        }
        else
        {
            try
            {
                GesBuild_Local.FromDocument(text);
            }
            catch (GesDocumentException exception)
            {
                Console.Error.WriteLine($"{display}({exception.Line},{exception.Column}): error {exception.Code}: {exception.Message}");
                return null;
            }
        }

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

    // Prints the names the build file declares no variable for and the values that are no Text, in file order; whether there
    // were any.
    internal bool Report(BuildFile file)
    {
        var diagnostics = new List<BuildFile.Diagnostic>(_diagnostics);
        foreach (var (name, offset) in _names)
            if (file.FindVariable(name) is null || BuildFile.BuiltinVariables.Contains(name))
                diagnostics.Add(new BuildFile.Diagnostic(offset, "build.unknownVariable", $"The build file declares no variable '{name}'."));
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Offset))
        {
            var (line, column) = GesDocumentSyntax.Location(_text, diagnostic.Offset);
            Console.Error.WriteLine($"{_display}({line},{column}): error {diagnostic.Code}: {diagnostic.Message}");
        }
        return diagnostics.Count > 0;
    }
}
