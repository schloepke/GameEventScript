// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values): it holds the canonical text
// in IdText, which equality, order and the wire use, builds from the elements of a set or from the value of any id, and gives
// them back. The runtime handle type of the embedded sources converts between value and text, so that the generated code
// writes the text exactly as the runtime does.
internal static partial class GesCSharpModelEmitter
{
    // The holder of the schema set whose handle types convert ids of several values, where no schema set of the generation does.
    internal static string IdTypesHolder(string suffix) => "__GesIdTypes" + suffix;

    // Whether a generation declares a handle with an id of several values.
    internal static bool HoldsIdValues(List<GesModelHandle> handles) => handles.Exists(handle => handle.IdValues is not null);

    // The embedded sources, parsed when a handle first converts an id.
    internal static void IdTypes(GesSchemaPlanner.Code code, string holder, List<GesSchemaSource> sources, bool builtin, bool shared)
    {
        code.Blank();
        code.Line($"/// <summary>The schema sources of {(shared ? "the generated files" : "this file")}, whose handle types convert ids of several values.</summary>");
        code.Line($"internal static class {holder}");
        code.Open("{");
        code.Line("private static GesSchemaSet? __set;");
        code.Blank();
        code.Line($"internal static GesSchemaSet Set => {GesSchemaPlanner.ParseOnce(builtin)}");
        code.Indent();
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];
            code.Line($"new GesSchemaSource({GesSchemaPlanner.Literal(source.Name, false)}, string.Join(\"\\n\", new[]");
            code.Open("{");
            foreach (var line in source.Text.Split('\n')) code.Line(GesSchemaPlanner.Literal(line, false) + ",");
            code.Close(index + 1 < sources.Count ? "}))," : GesSchemaPlanner.ParseOnceEnd);
        }

        code.Dedent();
        code.Close();
    }

    // The typed constructor of a set and the private one of a checked text.
    private static void IdConstructors(GesSchemaPlanner.Code code, string name, GesModelIdValues ids, string? version, bool projected)
    {
        var parameter = version is null ? "" : $", {version}? version = null";
        if (ids.IsSet)
        {
            code.Line("/// <summary>Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds");
            code.Line("/// the canonical text.</summary>");
            code.Line("/// <param name=\"id\">The elements.</param>");
            if (version is not null) code.Line("/// <param name=\"version\">The version, or null for none.</param>");
            code.Line($"/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"id\"/> is null{(ElementType(ids) == "string" ? " or holds null" : "")}.</exception>");
            code.Line("/// <exception cref=\"ArgumentException\">Thrown when the id does not take the elements, for example more different ones than its");
            code.Line("/// maximum.</exception>");
            code.Line($"public {name}(IEnumerable<{ElementType(ids)}> id{parameter})");
            code.Open("{");
            code.Line("if (id is null) throw new global::System.ArgumentNullException(nameof(id));");
            code.Line($"var items = new List<{ValueType}>();");
            code.Line($"foreach (var item in id) items.Add({ElementValue(ids)});");
            code.Line($"IdText = Canonical({ValueType}.GesList(items.ToArray()), nameof(id));");
            if (version is not null) code.Line("Version = version;");
            if (projected) code.Line("_projection = null;");
            code.Close();
            code.Blank();
        }

        code.Line($"private {name}(string idText{(version is null ? "" : $", {version}? version = null")})");
        code.Open("{");
        code.Line("IdText = idText;");
        if (version is not null) code.Line("Version = version;");
        if (projected) code.Line("_projection = null;");
        code.Close();
    }

    // IdText, the typed id of a set, the value of any id and the conversions from a value and a text.
    private static void IdMembers(GesSchemaPlanner.Code code, string name, GesModelHandle handle, GesModelIdValues ids, string? version, string idTypes)
    {
        var parameter = version is null ? "" : $", {version}? version = null";
        var argument = version is null ? "" : ", version";
        code.Line("/// <summary>Gets the canonical text of the id, which equality, order and the wire use.</summary>");
        code.Line("public string IdText { get; }");
        code.Blank();
        if (ids.IsSet)
        {
            code.Line($"/// <summary>Gets the elements of the id in order{(ids.Element == GesSchemaNodeKind.Quantized ? ", each rounded to its step" : "")}, read from the text on each call.</summary>");
            code.Line("/// <exception cref=\"InvalidOperationException\">Thrown for the default handle, which has no id.</exception>");
            code.Line($"public IReadOnlyList<{ElementType(ids)}> Id");
            code.Open("{");
            code.Line("get");
            code.Open("{");
            code.Line("var items = IdValue().AsList();");
            code.Line($"var result = new {ElementType(ids)}[items.Length];");
            code.Line($"for (var index = 0; index < result.Length; index++) result[index] = items[index].{(ElementType(ids) == "string" ? "AsText()" : ElementType(ids) == "long" ? "AsInteger()" : "AsNumber()")};");
            code.Line("return result;");
            code.Close();
            code.Close();
            code.Blank();
        }

        var declarer = GesSchemaPlanner.Literal(ids.Declarer, false);
        code.Line(ids.IsSet
            ? "/// <summary>Gets the value of the id: the sorted List its text stands for.</summary>"
            : $"/// <summary>Gets the value of the id: the <c>:{ids.Record}</c> its text stands for, whose absent fields are nothing.</summary>");
        code.Line("/// <returns>The value.</returns>");
        code.Line("/// <exception cref=\"InvalidOperationException\">Thrown for the default handle, which has no id.</exception>");
        code.Line($"public {ValueType} IdValue() => IdText is null");
        code.Line($"    ? throw new global::System.InvalidOperationException(\"The default handle has no id.\")");
        code.Line($"    : IdType.IdValue(GesHandle.Create({declarer}, {ValueType}.GesText(IdText)));");
        code.Blank();
        code.Line(ids.IsSet
            ? "/// <summary>Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the"
            : $"/// <summary>Creates a handle from the value of its id, a <c>:{ids.Record}</c> or a Map of its fields, whose defaults are filled in; the handle holds the");
        code.Line("/// canonical text.</summary>");
        code.Line("/// <param name=\"id\">The value.</param>");
        if (version is not null) code.Line("/// <param name=\"version\">The version, or null for none.</param>");
        code.Line("/// <returns>The handle.</returns>");
        code.Line("/// <exception cref=\"ArgumentException\">Thrown when the id does not take the value.</exception>");
        code.Line($"public static {name} FromIdValue({ValueType} id{parameter}) => new {name}(Canonical(id, nameof(id)){argument});");
        code.Blank();
        code.Line("/// <summary>Creates a handle from the canonical text of its id; only that text names the object.</summary>");
        code.Line("/// <param name=\"idText\">The canonical text.</param>");
        if (version is not null) code.Line("/// <param name=\"version\">The version, or null for none.</param>");
        code.Line("/// <returns>The handle.</returns>");
        code.Line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"idText\"/> is null.</exception>");
        code.Line("/// <exception cref=\"ArgumentException\">Thrown when the text is no canonical text of an id of the type.</exception>");
        code.Line($"public static {name} FromIdText(string idText{parameter})");
        code.Open("{");
        code.Line("if (idText is null) throw new global::System.ArgumentNullException(nameof(idText));");
        code.Line($"return IsIdText(idText) ? new {name}(idText{argument}) : throw new global::System.ArgumentException(\"The text is no id of @{handle.Name}.\", nameof(idText));");
        code.Close();
        code.Blank();
        code.Line("/// <summary>Gets whether a text is the canonical text of an id of the type, the only text that is one.</summary>");
        code.Line("/// <param name=\"text\">The text.</param>");
        code.Line("/// <returns>Whether the text is an id.</returns>");
        code.Line("public static bool IsIdText(string? text)");
        code.Open("{");
        code.Line("if (text is null) return false;");
        code.Line($"try {{ return IdType.Id!.Value.Takes({ValueType}.GesText(text)); }}");
        code.Line("catch (global::System.ArgumentException) { return false; }");
        code.Close();
        code.Blank();
        code.Line("// A handle of a text that the reader has checked.");
        code.Line($"internal static {name} Unchecked(string idText{(version is null ? "" : $", {version}? version = null")}) => new {name}(idText{argument});");
        code.Blank();
        code.Line("private static GesHandleType? __idType;");
        code.Blank();
        code.Line($"private static GesHandleType IdType => {GesSchemaPlanner.Once("__idType", $"{idTypes}.HandleType({declarer})")};");
        code.Blank();
        code.Line($"private static string Canonical({ValueType} value, string parameter)");
        code.Open("{");
        code.Line("try { return IdType.CreateHandle(value).Id.AsText(); }");
        code.Line("catch (global::System.ArgumentException exception) { throw new global::System.ArgumentException(exception.Message, parameter, exception); }");
        code.Close();
    }

    // The C# type of an element of a set: a Text or a tag's name, an integer, or a binary64 (a Percentage's ratio).
    private static string ElementType(GesModelIdValues ids) => ids.Element switch
    {
        GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag => "string",
        GesSchemaNodeKind.Integer => "long",
        _ => "double"
    };

    private static string ElementValue(GesModelIdValues ids)
    {
        var unit = GesSchemaLayoutBuilder.UnitName(ids.ElementType, ids.Unit);
        var withUnit = unit == "none" ? "" : ", " + UnitName(unit);
        return ids.Element switch
        {
            GesSchemaNodeKind.Text => $"{ValueType}.GesText(item ?? throw new global::System.ArgumentNullException(nameof(id)))",
            GesSchemaNodeKind.Tag => $"{ValueType}.GesTag(item ?? throw new global::System.ArgumentNullException(nameof(id)))",
            GesSchemaNodeKind.Integer => $"{ValueType}.GesInteger(item{withUnit})",
            _ when ids.ElementType == GesSchemaTypeKind.Percentage => $"{ValueType}.GesPercentage(item)",
            _ => $"{ValueType}.GesFloat(item{withUnit})"
        };
    }
}
