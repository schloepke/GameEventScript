// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The TypeScript members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values), as the C#
// struct's: it holds the canonical text in idText, builds from the elements of a set or the value of any id, and from a
// checked text, and gives them back through @gameeventscript/runtime/handle-id over the handle type of the smallest layout
// that holds it, which the class embeds.
extension GesTypeScriptHandles {
    // The constructor: from the elements of a set, or from the value of a record id.
    static func idConstructor(_ code: inout Code, _ name: String, _ ids: GesModelIdValues, _ version: String?, _ projected: Bool) {
        var parameters = ids.isSet ? "id: readonly \(idElementType(ids))[]" : "idValue: GesValue"
        if let version { parameters += ", version: \(version) | undefined = undefined" }
        if projected { parameters += ", projection: string = \"\"" }
        code.line("/**")
        code.line(
            ids.isSet
                ? " * Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds the canonical text."
                : " * Creates a handle from the value of its id, a `:\(ids.record)` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text."
        )
        code.line(ids.isSet ? " * @param id - The elements." : " * @param idValue - The value.")
        if version != nil { code.line(" * @param version - The version, or undefined for none.") }
        if projected { code.line(" * @param projection - The projection's name without `:`, or empty for the full view.") }
        code.line(" * @throws {@link GesApiError} when the id does not take the \(ids.isSet ? "elements" : "value")\(projected ? " or the type declares no such projection" : "").")
        code.line(" */")
        code.open("constructor(\(parameters)) {")
        if projected { code.line("if (projection !== \"\" && !\(name).__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @\" + \(name).typeName + \".\");") }
        code.line(ids.isSet ? "this.idText = \(name).__canonical(GesValue.list(id.map((item) => \(idElementValue(ids)))));" : "this.idText = \(name).__canonical(idValue);")
        if version != nil { code.line("this.version = version;") }
        if projected { code.line("this.projection = projection;") }
        code.close()
    }

    // The typed id of a set, the value of any id, the factories from a value and a checked text, the check of a text and the
    // internal factory of a checked one.
    static func idMembers(_ code: inout Code, _ name: String, _ handle: GesModelHandle, _ ids: GesModelIdValues, _ version: String?, _ projected: Bool) {
        let parameter = version.map { ", version: \($0) | undefined = undefined" } ?? ""
        let internalArguments = version == nil ? "" : ", version"
        let declarer = GesTypeScriptEmitter.quote(ids.declarer)
        code.blank()
        code.line("/** @internal */")
        code.line("private static readonly __idLayout = \(GesTypeScriptEmitter.quote(ids.layout));")
        code.line("/** @internal */")
        code.line("private static __idHandleType: GesLayoutHandleType | undefined;")
        code.blank()
        code.line("/** @internal The handle type that converts the id, bound from the embedded layout on first use. */")
        code.open("private static get __idType(): GesLayoutHandleType {")
        code.line("return (\(name).__idHandleType ??= GesSchemaLayout.parse(\(name).__idLayout).handleType(\(declarer)));")
        code.close()
        code.blank()
        code.line("/** @internal */")
        code.open("private static __canonical(value: GesValue): string {")
        code.line("return __gesCreateHandle(\(name).__idType, value).id.textValue!;")
        code.close()
        code.blank()
        code.line("/** @internal A handle of a checked canonical text, without a check. */")
        let internalParameters =
            "idText: string" + (version.map { ", version: \($0) | undefined = undefined" } ?? (projected ? ", _version: undefined = undefined" : "")) + (projected ? ", projection: string = \"\"" : "")
        code.open("static __unchecked(\(internalParameters)): \(name) {")
        let fields = "idText" + (version == nil ? "" : ", version") + (projected ? ", projection" : "")
        code.line("return Object.assign(Object.create(\(name).prototype) as \(name), { \(fields) });")
        code.close()
        if ids.isSet {
            code.blank()
            code.line("/** The elements of the id in order\(ids.element == .quantized ? ", each rounded to its step" : ""), read from the text on each call. */")
            code.open("get id(): \(idElementType(ids))[] {")
            code.line("return this.idValue().listValue!.map((item) => \(idElementRead(ids)));")
            code.close()
        }

        code.blank()
        code.line(ids.isSet ? "/** The value of the id: the sorted List its text stands for. */" : "/** The value of the id: the `:\(ids.record)` its text stands for, whose absent fields are Nothing. */")
        code.open("idValue(): GesValue {")
        code.line("return __gesIdValue(\(name).__idType, GesHandle.create(\(declarer), GesValue.text(this.idText)));")
        code.close()
        code.blank()
        code.line("/**")
        code.line(
            ids.isSet
                ? " * Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the canonical text."
                : " * Creates a handle from the value of its id, a `:\(ids.record)` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text."
        )
        code.line(" * @throws {@link GesApiError} when the id does not take the value.")
        code.line(" */")
        code.open("static fromIdValue(idValue: GesValue\(parameter)): \(name) {")
        code.line("return \(name).__unchecked(\(name).__canonical(idValue)\(internalArguments));")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Creates a handle from the canonical text of its id; only that text names the object.")
        code.line(" * @throws {@link GesApiError} when the text is no canonical text of an id of the type.")
        code.line(" */")
        code.open("static fromIdText(idText: string\(parameter)): \(name) {")
        code.line("if (!\(name).isIdText(idText)) throw new GesApiError(\(GesTypeScriptEmitter.quote("The text is no id of @" + handle.name + ".")));")
        code.line("return \(name).__unchecked(idText\(internalArguments));")
        code.close()
        code.blank()
        code.line("/** Whether a text is the canonical text of an id of the type, the only text that is one. */")
        code.open("static isIdText(text: string): boolean {")
        code.open("try {")
        code.line("__gesIdValue(\(name).__idType, GesHandle.create(\(declarer), GesValue.text(text)));")
        code.line("return true;")
        code.close("} catch (error) {")
        code.indent()
        code.line("if (error instanceof GesApiError) return false;")
        code.line("throw error;")
        code.close()
        code.close()
    }

    // The TypeScript type of an element of a set: a Text or a tag's name, an integer as a bigint, or a binary64 (a Percentage's
    // ratio).
    private static func idElementType(_ ids: GesModelIdValues) -> String {
        switch ids.element {
        case .text, .tag: "string"
        case .integer: "bigint"
        default: "number"
        }
    }

    private static func idElementValue(_ ids: GesModelIdValues) -> String {
        let unit = GesSchemaLayoutBuilder.unitName(ids.elementType, ids.unit)
        let withUnit = unit == "none" ? "" : ", GesQuantityUnit." + unit
        switch ids.element {
        case .text: return "GesValue.text(item)"
        case .tag: return "GesValue.tag(item)"
        case .integer: return "GesValue.integer(item\(withUnit))"
        default: return ids.elementType == .percentage ? "GesValue.percentage(item)" : "GesValue.float(item\(withUnit))"
        }
    }

    private static func idElementRead(_ ids: GesModelIdValues) -> String {
        switch ids.element {
        case .text, .tag: "item.textValue!"
        case .integer: "item.integerValue!"
        default: "item.floatValue ?? Number(item.integerValue!)"
        }
    }
}
