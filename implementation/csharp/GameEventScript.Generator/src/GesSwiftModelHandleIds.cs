// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The Swift members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values), as the C# struct's: it
// holds the canonical text in idText, builds from the elements of a set, the value of any id or a checked text, and gives them
// back through the runtime handle type of the embedded sources.
internal static partial class GesSwiftModelEmitter
{
    // The holder of the schema set whose handle types convert ids of several values, where no schema set of the generation does.
    internal static string IdTypesHolder(string suffix) => "__GesIdTypes" + suffix;

    // Whether a generation declares a handle with an id of several values.
    internal static bool HoldsIdValues(List<GesModelHandle> handles) => handles.Exists(handle => handle.IdValues is not null);

    // The embedded sources, parsed when a handle first converts an id.
    internal static void IdTypes(GesSchemaPlanner.Code code, string holder, List<GesSchemaSource> sources, bool builtin, bool shared)
    {
        code.Blank();
        code.Line($"/// The schema sources of {(shared ? "the generated files" : "this file")}, whose handle types convert ids of several values.");
        code.Open($"{(shared ? "" : "private ")}enum {holder} {{");
        code.Line("// Cannot fail: the generator read the same sources.");
        code.Open($"static let set = try! {GesSchemaPlanner.ParseCall(builtin, true).Substring("try ".Length)}");
        foreach (var source in sources)
        {
            code.Open($"GesSchemaSource(name: {GesSchemaPlanner.Literal(source.Name, true)}, text: [");
            foreach (var line in source.Text.Split('\n')) code.Line(GesSchemaPlanner.Literal(line, true) + ",");
            code.Close("].joined(separator: \"\\n\")),");
        }

        code.Close("])");
        code.Close();
    }

    // The initializers from the elements of a set, the value of any id and a checked text, the typed id of a set, the value of
    // any id and the check of a text.
    private static void IdInitializers(GesSchemaPlanner.Code code, string name, GesModelHandle handle, GesModelIdValues ids, string? version, string access)
    {
        var parameter = version is null ? "" : $", version: {version}? = nil";
        var argument = version is null ? "" : ", version: version";
        var element = ElementType(ids);
        if (ids.IsSet)
        {
            code.Line("/// Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds the canonical text.");
            code.Line("///");
            code.Line("/// - Parameters:");
            code.Line("///   - id: The elements.");
            if (version is not null) code.Line("///   - version: The version, or nil for none.");
            code.Line("/// - Throws: `GesApiError.invalidArgument` when the id does not take the elements, for example more different ones than its maximum.");
            code.Open($"{access}init(id: [{element}]{parameter}) throws(GesApiError) {{");
            if (ids.Element == GesSchemaNodeKind.Tag)
            {
                code.Line("var items: [GesValue] = []");
                code.Line("items.reserveCapacity(id.count)");
                code.Open("for item in id {");
                code.Line("guard let value = try? GesValue.tag(item) else { throw .invalidArgument(\"'\\(item)' is no tag name.\") }");
                code.Line("items.append(value)");
                code.Close();
                code.Line($"self.init(uncheckedId: try Self.canonical(.list(items)){argument})");
            }
            else code.Line($"self.init(uncheckedId: try Self.canonical(.list(id.map {{ {ElementValue(ids)} }})){argument})");
            code.Close();
            code.Blank();
        }

        code.Line(ids.IsSet
            ? "/// Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the canonical text."
            : $"/// Creates a handle from the value of its id, a `:{ids.Record}` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text.");
        code.Line("///");
        code.Line("/// - Parameters:");
        code.Line("///   - idValue: The value.");
        if (version is not null) code.Line("///   - version: The version, or nil for none.");
        code.Line("/// - Throws: `GesApiError.invalidArgument` when the id does not take the value.");
        code.Open($"{access}init(idValue: GesValue{parameter}) throws(GesApiError) {{");
        code.Line($"self.init(uncheckedId: try Self.canonical(idValue){argument})");
        code.Close();
        code.Blank();
        code.Line("/// Creates a handle from the canonical text of its id; only that text names the object.");
        code.Line("///");
        code.Line("/// - Parameters:");
        code.Line("///   - idText: The canonical text.");
        if (version is not null) code.Line("///   - version: The version, or nil for none.");
        code.Line("/// - Throws: `GesApiError.invalidArgument` when the text is no canonical text of an id of the type.");
        code.Open($"{access}init(idText: String{parameter}) throws(GesApiError) {{");
        code.Line($"guard Self.isIdText(idText) else {{ throw .invalidArgument({GesSchemaPlanner.Literal("The text is no id of @" + handle.Name + ".", true)}) }}");
        code.Line($"self.init(uncheckedId: idText{argument})");
        code.Close();
        code.Blank();
        if (ids.IsSet)
        {
            code.Line($"/// The elements of the id in order{(ids.Element == GesSchemaNodeKind.Quantized ? ", each rounded to its step" : "")}, read from the text on each call.");
            code.Line($"{access}var id: [{element}] {{ idValue.asList.map {{ $0.{(element == "String" ? "asText" : element == "Int64" ? "asInteger" : "asNumber")} }} }}");
            code.Blank();
        }

        var declarer = GesSchemaPlanner.Literal(ids.Declarer, true);
        code.Line(ids.IsSet ? "/// The value of the id: the sorted List its text stands for." : $"/// The value of the id: the `:{ids.Record}` its text stands for, whose absent fields are nothing.");
        code.Line("// Cannot fail: the text is an id of the type.");
        code.Line($"{access}var idValue: GesValue {{ try! Self.idType.idValue(GesHandle(typeName: {declarer}, id: .text(idText))) }}");
        code.Blank();
        code.Line("/// Whether a text is the canonical text of an id of the type, the only text that is one.");
        code.Line($"{access}static func isIdText(_ text: String) -> Bool {{ idType.id!.takes(.text(text)) }}");
        code.Blank();
        code.Open("private static func canonical(_ value: GesValue) throws(GesApiError) -> String {");
        code.Line("do { return try idType.handle(value).id.asText } catch let error as GesApiError { throw error } catch { throw .invalidArgument(\"\\(error)\") }");
        code.Close();
    }

    // The type that converts the id, declared once per handle type.
    private static void IdType(GesSchemaPlanner.Code code, GesModelIdValues ids, string idTypes)
    {
        code.Blank();
        code.Line("// Cannot fail: the generator read the same handle type.");
        code.Line($"private static let idType = try! {idTypes}.handleType({GesSchemaPlanner.Literal(ids.Declarer, true)})");
    }

    // The Swift type of an element of a set: a Text or a tag's name, an integer, or a binary64 (a Percentage's ratio).
    private static string ElementType(GesModelIdValues ids) => ids.Element switch
    {
        GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag => "String",
        GesSchemaNodeKind.Integer => "Int64",
        _ => "Double"
    };

    private static string ElementValue(GesModelIdValues ids)
    {
        var unit = GesSchemaLayoutBuilder.UnitName(ids.ElementType, ids.Unit);
        var withUnit = unit == "none" ? "" : ", unit: ." + unit;
        return ids.Element switch
        {
            GesSchemaNodeKind.Text => "GesValue.text($0)",
            GesSchemaNodeKind.Integer => $"GesValue.integer($0{withUnit})",
            _ when ids.ElementType == GesSchemaTypeKind.Percentage => "GesValue.percentage($0)",
            _ => $"GesValue.float($0{withUnit})"
        };
    }
}
