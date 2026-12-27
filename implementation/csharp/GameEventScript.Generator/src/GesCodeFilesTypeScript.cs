// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Generator;

// TypeScript files: ES modules without namespaces. Each file imports exactly the names it uses, so that strict compilers
// with unused-import checks accept it: the runtime's and the network's from their packages, and in split output the
// declarations of other files from those files.
internal static partial class GesCodeFiles
{
    // The exports of @gameeventscript/runtime that generated code may name.
    private static readonly string[] RuntimeNames =
    [
        "GameEventScriptMessage", "GesApiError", "GesBitReader", "GesBitWriter", "GesBox", "GesBytecodeTypeKind", "GesClock", "GesDate", "GesDateTime", "GesDisc", "GesDuration", "GesHandle", "GesHandlerSet", "GesInstant", "GesLayoutHandleType", "GesMessageArgument",
        "GesMessageSignature", "GesModelFailure", "GesPoint", "GesPoly", "GesQuantityUnit", "GesSchemaLayout", "GesTime", "GesTypeReference", "GesValue", "GesValueMap", "GesVector", "GesWireError", "GesWireRules", "GesYearMonth", "GesYearWeek"
    ];

    // The exports of @gameeventscript/runtime/handle-id that generated code names, each under a private name.
    private static readonly string[] HandleIdNames = ["createHandle as __gesCreateHandle", "idValue as __gesIdValue"];

    // The exports of @gameeventscript/runtime/time that the numeric parts of date and time values in computed fields name, each
    // under a private name.
    private static readonly string[] TimeNames = ["dayOfYear as __gesDayOfYear", "days as __gesDays", "week as __gesWeek", "weekYear as __gesWeekYear", "weekday as __gesWeekday"];

    // The exports of @gameeventscript/network that generated code may name.
    private static readonly string[] NetworkNames =
    [
        "GesBoundNetwork", "GesNetworkCache", "GesNetworkClientEnd", "GesNetworkConnection", "GesNetworkConnector", "GesNetworkEndEvent", "GesNetworkOptions",
        "GesNetworkSecurity", "GesNetworkSendStatus", "GesStoreEntry"
    ];

    // The imported names that are types only, which an import marks with `type` for compilers with verbatimModuleSyntax.
    private static readonly HashSet<string> TypeOnlyNames = new(StringComparer.Ordinal)
    {
        "GesClock", "GesLayoutHandleType", "GesModelFailure", "GesNetworkConnector", "GesNetworkEndEvent", "GesNetworkSecurity", "GesNetworkSendStatus"
    };

    // The names that generated TypeScript must not declare, since it imports them.
    internal static IEnumerable<string> TypeScriptImported()
    {
        foreach (var name in RuntimeNames) yield return name;
        foreach (var name in NetworkNames) yield return name;
    }

    private static string TypeScriptSingle(GesCodeDocument document)
    {
        var body = TypeScriptBody(document.Units);
        return document.Header + TypeScriptImports(body, [], [], null) + body;
    }

    // Each file with the imports of what it names: the shared file first when it holds anything, then one per group.
    private static List<GesGeneratedFile> TypeScriptFiles(GesCodeDocument document, string shared, List<GesCodeUnit> sharedUnits, List<(string Name, List<GesCodeUnit> Units)> groups)
    {
        var bodies = new List<(string Name, string Body)>();
        if (sharedUnits.Count > 0) bodies.Add((shared, TypeScriptBody(sharedUnits)));
        foreach (var (name, units) in groups) bodies.Add((name, TypeScriptBody(units)));
        var declaredBy = new Dictionary<string, string>(StringComparer.Ordinal);
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, body) in bodies)
        {
            foreach (var (declared, type) in TypeScriptDeclared(body))
            {
                declaredBy.TryAdd(declared, name);
                if (!type) values.Add(declared);
            }
        }
        var files = new List<GesGeneratedFile>();
        foreach (var (name, body) in bodies)
            files.Add(new GesGeneratedFile(name, Header(document) + TypeScriptImports(body, declaredBy, values, name) + body));
        return files;
    }

    // The units, one blank line apart, at file level.
    private static string TypeScriptBody(List<GesCodeUnit> units)
    {
        var code = new GesSchemaPlanner.Code();
        Units(code, units);
        return code.ToString();
    }

    // The import lines, then a blank line; none when the body names nothing of another module.
    // A name that another file declares only as a type is imported with `type`, as are the runtime's types.
    private static string TypeScriptImports(string body, Dictionary<string, string> declaredBy, HashSet<string> values, string? file)
    {
        var used = TypeScriptIdentifiers(body);
        var own = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, _) in TypeScriptDeclared(body)) own.Add(name);
        var text = new StringBuilder();
        Import(text, Array.ConvertAll(Array.FindAll(RuntimeNames, used.Contains), Typed), "@gameeventscript/runtime");
        // Handles of ids of several values convert through the entry point handle-id, under names no schema declares.
        Import(text, Array.FindAll(HandleIdNames, name => used.Contains(name.Substring(name.LastIndexOf(' ') + 1))), "@gameeventscript/runtime/handle-id");
        Import(text, Array.FindAll(TimeNames, name => used.Contains(name.Substring(name.LastIndexOf(' ') + 1))), "@gameeventscript/runtime/time");
        Import(text, Array.ConvertAll(Array.FindAll(NetworkNames, used.Contains), Typed), "@gameeventscript/network");
        var others = new SortedDictionary<string, List<string>>(GesText.ScalarComparer);
        foreach (var (name, owner) in declaredBy)
        {
            if (owner == file || own.Contains(name) || !used.Contains(name)) continue;
            if (!others.TryGetValue(owner, out var names)) others.Add(owner, names = []);
            names.Add(values.Contains(name) ? name : "type " + name);
        }

        foreach (var (owner, names) in others)
        {
            names.Sort((left, right) => GesText.CompareScalarOrdinal(Bare(left), Bare(right)));
            Import(text, names.ToArray(), "./" + owner.Substring(0, owner.Length - 3) + ".js");
        }

        return text.Length == 0 ? "" : text.Append('\n').ToString();
    }

    private static string Typed(string name) => TypeOnlyNames.Contains(name) ? "type " + name : name;

    private static string Bare(string name) => name.StartsWith("type ", StringComparison.Ordinal) ? name.Substring(5) : name;

    private static void Import(StringBuilder text, string[] names, string module)
    {
        if (names.Length == 0) return;
        text.Append("import { ").Append(string.Join(", ", names)).Append(" } from \"").Append(module).Append("\";\n");
    }

    // The names a body declares at file level: every exported class, type, interface, function and constant, and whether the
    // declaration is a type only.
    private static IEnumerable<(string Name, bool Type)> TypeScriptDeclared(string body)
    {
        foreach (var line in body.Split('\n'))
        {
            var rest = line.StartsWith("export ", StringComparison.Ordinal) ? line.Substring(7) : null;
            if (rest is null) continue;
            if (rest.StartsWith("abstract ", StringComparison.Ordinal)) rest = rest.Substring(9);
            foreach (var keyword in (string[])["class ", "type ", "interface ", "function ", "const "])
            {
                if (!rest.StartsWith(keyword, StringComparison.Ordinal)) continue;
                var start = keyword.Length;
                var end = start;
                while (end < rest.Length && (char.IsLetterOrDigit(rest[end]) || rest[end] is '_' or '$')) end++;
                if (end > start) yield return (rest.Substring(start, end - start), keyword is "type " or "interface ");
                break;
            }
        }
    }

    // The identifiers of code outside comments and string literals.
    private static HashSet<string> TypeScriptIdentifiers(string body)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        while (index < body.Length)
        {
            var character = body[index];
            if (character == '/' && index + 1 < body.Length && body[index + 1] == '/')
            {
                while (index < body.Length && body[index] != '\n') index++;
                continue;
            }

            if (character == '/' && index + 1 < body.Length && body[index + 1] == '*')
            {
                var end = body.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? body.Length : end + 2;
                continue;
            }

            if (character is '"' or '\'' or '`')
            {
                index++;
                while (index < body.Length && body[index] != character)
                {
                    if (body[index] == '\\') index++;
                    index++;
                }

                index++;
                continue;
            }

            if (char.IsLetter(character) || character is '_' or '$')
            {
                var start = index;
                while (index < body.Length && (char.IsLetterOrDigit(body[index]) || body[index] is '_' or '$')) index++;
                // A member after a dot is no free name.
                if (start == 0 || body[start - 1] != '.') names.Add(body.Substring(start, index - start));
                continue;
            }

            index++;
        }

        return names;
    }
}
