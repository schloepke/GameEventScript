// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Generator;

// The TypeScript members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values), as the C#
// struct's: it holds the canonical text in idText, builds from the elements of a set or the value of any id, and from a
// checked text, and gives them back through @gameeventscript/runtime/handle-id over the handle type of the smallest layout
// that holds it, which the class embeds.
internal static partial class GesTypeScriptHandles
{
    // The constructor: from the elements of a set, or from the value of a record id.
    private static void IdConstructor(GesSchemaPlanner.Code code, string name, GesModelIdValues ids, string? version, bool projected)
    {
        var parameters = ids.IsSet ? $"id: readonly {ElementType(ids)}[]" : "idValue: GesValue";
        if (version is not null) parameters += $", version: {version} | undefined = undefined";
        if (projected) parameters += ", projection: string = \"\"";
        code.Line("/**");
        code.Line(ids.IsSet
            ? " * Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds the canonical text."
            : $" * Creates a handle from the value of its id, a `:{ids.Record}` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text.");
        code.Line(ids.IsSet ? " * @param id - The elements." : " * @param idValue - The value.");
        if (version is not null) code.Line(" * @param version - The version, or undefined for none.");
        if (projected) code.Line(" * @param projection - The projection's name without `:`, or empty for the full view.");
        code.Line($" * @throws {{@link GesApiError}} when the id does not take the {(ids.IsSet ? "elements" : "value")}{(projected ? " or the type declares no such projection" : "")}.");
        code.Line(" */");
        code.Open($"constructor({parameters}) {{");
        if (projected) code.Line($"if (projection !== \"\" && !{name}.__isProjection(projection)) throw new GesApiError(\"'\" + projection + \"' is no projection of @\" + {name}.typeName + \".\");");
        code.Line(ids.IsSet ? $"this.idText = {name}.__canonical(GesValue.list(id.map((item) => {ElementValue(ids)})));" : $"this.idText = {name}.__canonical(idValue);");
        if (version is not null) code.Line("this.version = version;");
        if (projected) code.Line("this.projection = projection;");
        code.Close();
    }

    // The typed id of a set, the value of any id, the factories from a value and a checked text, the check of a text and the
    // internal factory of a checked one.
    private static void IdMembers(GesSchemaPlanner.Code code, string name, GesModelHandle handle, GesModelIdValues ids, string? version, bool projected)
    {
        var parameter = version is null ? "" : $", version: {version} | undefined = undefined";
        var internalArguments = version is null ? "" : ", version";
        code.Blank();
        code.Line("/** @internal */");
        code.Line($"private static readonly __idLayout = {GesTypeScriptEmitter.Quote(ids.Layout)};");
        code.Line("/** @internal */");
        code.Line("private static __idHandleType: GesLayoutHandleType | undefined;");
        code.Blank();
        code.Line("/** @internal The handle type that converts the id, bound from the embedded layout on first use. */");
        code.Open("private static get __idType(): GesLayoutHandleType {");
        code.Line($"return ({name}.__idHandleType ??= GesSchemaLayout.parse({name}.__idLayout).handleType({GesTypeScriptEmitter.Quote(ids.Declarer)}));");
        code.Close();
        code.Blank();
        code.Line("/** @internal */");
        code.Open("private static __canonical(value: GesValue): string {");
        code.Line($"return __gesCreateHandle({name}.__idType, value).id.textValue!;");
        code.Close();
        code.Blank();
        code.Line("/** @internal A handle of a checked canonical text, without a check. */");
        var internalParameters = "idText: string" + (version is null ? projected ? ", _version: undefined = undefined" : "" : $", version: {version} | undefined = undefined") + (projected ? ", projection: string = \"\"" : "");
        code.Open($"static __unchecked({internalParameters}): {name} {{");
        var fields = "idText" + (version is null ? "" : ", version") + (projected ? ", projection" : "");
        code.Line($"return Object.assign(Object.create({name}.prototype) as {name}, {{ {fields} }});");
        code.Close();
        if (ids.IsSet)
        {
            code.Blank();
            code.Line($"/** The elements of the id in order{(ids.Element == GesSchemaNodeKind.Quantized ? ", each rounded to its step" : "")}, read from the text on each call. */");
            code.Open($"get id(): {ElementType(ids)}[] {{");
            code.Line($"return this.idValue().listValue!.map((item) => {ElementRead(ids)});");
            code.Close();
        }

        code.Blank();
        code.Line(ids.IsSet ? "/** The value of the id: the sorted List its text stands for. */" : $"/** The value of the id: the `:{ids.Record}` its text stands for, whose absent fields are Nothing. */");
        code.Open("idValue(): GesValue {");
        code.Line($"return __gesIdValue({name}.__idType, GesHandle.create({GesTypeScriptEmitter.Quote(ids.Declarer)}, GesValue.text(this.idText)));");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(ids.IsSet
            ? " * Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the canonical text."
            : $" * Creates a handle from the value of its id, a `:{ids.Record}` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text.");
        code.Line(" * @throws {@link GesApiError} when the id does not take the value.");
        code.Line(" */");
        code.Open($"static fromIdValue(idValue: GesValue{parameter}): {name} {{");
        code.Line($"return {name}.__unchecked({name}.__canonical(idValue){internalArguments});");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Creates a handle from the canonical text of its id; only that text names the object.");
        code.Line(" * @throws {@link GesApiError} when the text is no canonical text of an id of the type.");
        code.Line(" */");
        code.Open($"static fromIdText(idText: string{parameter}): {name} {{");
        code.Line($"if (!{name}.isIdText(idText)) throw new GesApiError({GesTypeScriptEmitter.Quote("The text is no id of @" + handle.Name + ".")});");
        code.Line($"return {name}.__unchecked(idText{internalArguments});");
        code.Close();
        code.Blank();
        code.Line("/** Whether a text is the canonical text of an id of the type, the only text that is one. */");
        code.Open("static isIdText(text: string): boolean {");
        code.Open("try {");
        code.Line($"__gesIdValue({name}.__idType, GesHandle.create({GesTypeScriptEmitter.Quote(ids.Declarer)}, GesValue.text(text)));");
        code.Line("return true;");
        code.Close("} catch (error) {");
        code.Indent();
        code.Line("if (error instanceof GesApiError) return false;");
        code.Line("throw error;");
        code.Close();
        code.Close();
    }

    // The TypeScript type of an element of a set: a Text or a tag's name, an integer as a bigint, or a binary64 (a Percentage's
    // ratio).
    private static string ElementType(GesModelIdValues ids) => ids.Element switch
    {
        GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag => "string",
        GesSchemaNodeKind.Integer => "bigint",
        _ => "number"
    };

    private static string ElementValue(GesModelIdValues ids)
    {
        var unit = GesSchemaLayoutBuilder.UnitName(ids.ElementType, ids.Unit);
        var withUnit = unit == "none" ? "" : ", GesQuantityUnit." + unit;
        return ids.Element switch
        {
            GesSchemaNodeKind.Text => "GesValue.text(item)",
            GesSchemaNodeKind.Tag => "GesValue.tag(item)",
            GesSchemaNodeKind.Integer => $"GesValue.integer(item{withUnit})",
            _ when ids.ElementType == GesSchemaTypeKind.Percentage => "GesValue.percentage(item)",
            _ => $"GesValue.float(item{withUnit})"
        };
    }

    private static string ElementRead(GesModelIdValues ids) => ids.Element switch
    {
        GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag => "item.textValue!",
        GesSchemaNodeKind.Integer => "item.integerValue!",
        _ => "item.floatValue ?? Number(item.integerValue!)"
    };
}
