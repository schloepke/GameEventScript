// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The C# members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values): it holds the canonical text
// in IdText, builds from the elements of a set, the value of any id or a checked text, and gives them back through the runtime
// handle type of the embedded sources.
extension GesCSharpModelEmitter {
    // The holder of the schema set whose handle types convert ids of several values, where no schema set of the generation does.
    static func idTypesHolder(_ suffix: String) -> String { "__GesIdTypes" + suffix }

    // Whether a generation declares a handle with an id of several values.
    static func holdsIdValues(_ handles: [GesModelHandle]) -> Bool { handles.contains { $0.idValues != nil } }

    // The embedded sources, parsed when a handle first converts an id.
    static func idTypes(_ code: inout Code, _ holder: String, _ sources: [GesSchemaSource], _ builtin: Bool, _ shared: Bool) {
        code.blank()
        code.line("/// <summary>The schema sources of \(shared ? "the generated files" : "this file"), whose handle types convert ids of several values.</summary>")
        code.line("internal static class \(holder)")
        code.open("{")
        code.line("private static GesSchemaSet? __set;")
        code.blank()
        code.line("internal static GesSchemaSet Set => \(GesSchemaPlanner.parseOnce(builtin))")
        code.indent()
        for (index, source) in sources.enumerated() {
            code.line("new GesSchemaSource(\(GesSchemaPlanner.literal(source.name, swift: false)), string.Join(\"\\n\", new[]")
            code.open("{")
            for line in GesSchemaPlanner.lines(source.text) { code.line(GesSchemaPlanner.literal(line, swift: false) + ",") }
            code.close(index + 1 < sources.count ? "}))," : GesSchemaPlanner.parseOnceEnd)
        }
        code.dedent()
        code.close()
    }

    // The typed constructor of a set and the private one of a checked text.
    static func idConstructors(_ code: inout Code, _ name: String, _ ids: GesModelIdValues, _ version: String?, _ projected: Bool) {
        let parameter = version.map { ", \($0)? version = null" } ?? ""
        if ids.isSet {
            code.line("/// <summary>Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds")
            code.line("/// the canonical text.</summary>")
            code.line("/// <param name=\"id\">The elements.</param>")
            if version != nil { code.line("/// <param name=\"version\">The version, or null for none.</param>") }
            code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"id\"/> is null\(idElementType(ids) == "string" ? " or holds null" : "").</exception>")
            code.line("/// <exception cref=\"ArgumentException\">Thrown when the id does not take the elements, for example more different ones than its")
            code.line("/// maximum.</exception>")
            code.line("public \(name)(IEnumerable<\(idElementType(ids))> id\(parameter))")
            code.open("{")
            code.line("if (id is null) throw new global::System.ArgumentNullException(nameof(id));")
            code.line("var items = new List<\(valueType)>();")
            code.line("foreach (var item in id) items.Add(\(idElementValue(ids)));")
            code.line("IdText = Canonical(\(valueType).GesList(items.ToArray()), nameof(id));")
            if version != nil { code.line("Version = version;") }
            if projected { code.line("_projection = null;") }
            code.close()
            code.blank()
        }

        code.line("private \(name)(string idText\(parameter))")
        code.open("{")
        code.line("IdText = idText;")
        if version != nil { code.line("Version = version;") }
        if projected { code.line("_projection = null;") }
        code.close()
    }

    // IdText, the typed id of a set, the value of any id and the conversions from a value and a text.
    static func idMembers(_ code: inout Code, _ name: String, _ handle: GesModelHandle, _ ids: GesModelIdValues, _ version: String?, _ idTypes: String) {
        let parameter = version.map { ", \($0)? version = null" } ?? ""
        let argument = version == nil ? "" : ", version"
        let element = idElementType(ids)
        code.line("/// <summary>Gets the canonical text of the id, which equality, order and the wire use.</summary>")
        code.line("public string IdText { get; }")
        code.blank()
        if ids.isSet {
            code.line("/// <summary>Gets the elements of the id in order\(ids.element == .quantized ? ", each rounded to its step" : ""), read from the text on each call.</summary>")
            code.line("/// <exception cref=\"InvalidOperationException\">Thrown for the default handle, which has no id.</exception>")
            code.line("public IReadOnlyList<\(element)> Id")
            code.open("{")
            code.line("get")
            code.open("{")
            code.line("var items = IdValue().AsList();")
            code.line("var result = new \(element)[items.Length];")
            code.line("for (var index = 0; index < result.Length; index++) result[index] = items[index].\(element == "string" ? "AsText()" : element == "long" ? "AsInteger()" : "AsNumber()");")
            code.line("return result;")
            code.close()
            code.close()
            code.blank()
        }

        let declarer = GesSchemaPlanner.literal(ids.declarer, swift: false)
        code.line(
            ids.isSet
                ? "/// <summary>Gets the value of the id: the sorted List its text stands for.</summary>"
                : "/// <summary>Gets the value of the id: the <c>:\(ids.record)</c> its text stands for, whose absent fields are nothing.</summary>"
        )
        code.line("/// <returns>The value.</returns>")
        code.line("/// <exception cref=\"InvalidOperationException\">Thrown for the default handle, which has no id.</exception>")
        code.line("public \(valueType) IdValue() => IdText is null")
        code.line("    ? throw new global::System.InvalidOperationException(\"The default handle has no id.\")")
        code.line("    : IdType.IdValue(GesHandle.Create(\(declarer), \(valueType).GesText(IdText)));")
        code.blank()
        code.line(
            ids.isSet
                ? "/// <summary>Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the"
                : "/// <summary>Creates a handle from the value of its id, a <c>:\(ids.record)</c> or a Map of its fields, whose defaults are filled in; the handle holds the"
        )
        code.line("/// canonical text.</summary>")
        code.line("/// <param name=\"id\">The value.</param>")
        if version != nil { code.line("/// <param name=\"version\">The version, or null for none.</param>") }
        code.line("/// <returns>The handle.</returns>")
        code.line("/// <exception cref=\"ArgumentException\">Thrown when the id does not take the value.</exception>")
        code.line("public static \(name) FromIdValue(\(valueType) id\(parameter)) => new \(name)(Canonical(id, nameof(id))\(argument));")
        code.blank()
        code.line("/// <summary>Creates a handle from the canonical text of its id; only that text names the object.</summary>")
        code.line("/// <param name=\"idText\">The canonical text.</param>")
        if version != nil { code.line("/// <param name=\"version\">The version, or null for none.</param>") }
        code.line("/// <returns>The handle.</returns>")
        code.line("/// <exception cref=\"ArgumentNullException\">Thrown when <paramref name=\"idText\"/> is null.</exception>")
        code.line("/// <exception cref=\"ArgumentException\">Thrown when the text is no canonical text of an id of the type.</exception>")
        code.line("public static \(name) FromIdText(string idText\(parameter))")
        code.open("{")
        code.line("if (idText is null) throw new global::System.ArgumentNullException(nameof(idText));")
        code.line("return IsIdText(idText) ? new \(name)(idText\(argument)) : throw new global::System.ArgumentException(\"The text is no id of @\(handle.name).\", nameof(idText));")
        code.close()
        code.blank()
        code.line("/// <summary>Gets whether a text is the canonical text of an id of the type, the only text that is one.</summary>")
        code.line("/// <param name=\"text\">The text.</param>")
        code.line("/// <returns>Whether the text is an id.</returns>")
        code.line("public static bool IsIdText(string? text)")
        code.open("{")
        code.line("if (text is null) return false;")
        code.line("try { return IdType.Id!.Value.Takes(\(valueType).GesText(text)); }")
        code.line("catch (global::System.ArgumentException) { return false; }")
        code.close()
        code.blank()
        code.line("// A handle of a text that the reader has checked.")
        code.line("internal static \(name) Unchecked(string idText\(version.map { ", \($0)? version = null" } ?? "")) => new \(name)(idText\(argument));")
        code.blank()
        code.line("private static GesHandleType? __idType;")
        code.blank()
        code.line("private static GesHandleType IdType => " + GesSchemaPlanner.once("__idType", "\(idTypes).HandleType(\(declarer))") + ";")
        code.blank()
        code.line("private static string Canonical(\(valueType) value, string parameter)")
        code.open("{")
        code.line("try { return IdType.CreateHandle(value).Id.AsText(); }")
        code.line("catch (global::System.ArgumentException exception) { throw new global::System.ArgumentException(exception.Message, parameter, exception); }")
        code.close()
    }

    // The C# type of an element of a set: a Text or a tag's name, an integer, or a binary64 (a Percentage's ratio).
    private static func idElementType(_ ids: GesModelIdValues) -> String {
        switch ids.element {
        case .text, .tag: "string"
        case .integer: "long"
        default: "double"
        }
    }

    private static func idElementValue(_ ids: GesModelIdValues) -> String {
        let unit = GesSchemaLayoutBuilder.unitName(ids.elementType, ids.unit)
        let withUnit = unit == "none" ? "" : ", " + unitName(unit)
        switch ids.element {
        case .text: return "\(valueType).GesText(item ?? throw new global::System.ArgumentNullException(nameof(id)))"
        case .tag: return "\(valueType).GesTag(item ?? throw new global::System.ArgumentNullException(nameof(id)))"
        case .integer: return "\(valueType).GesInteger(item\(withUnit))"
        default: return ids.elementType == .percentage ? "\(valueType).GesPercentage(item)" : "\(valueType).GesFloat(item\(withUnit))"
        }
    }
}
