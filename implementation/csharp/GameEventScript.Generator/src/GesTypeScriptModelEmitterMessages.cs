// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The TypeScript model messages and model message sets: a message is a class of its arguments and a Boolean per tag, a set
// holds its parameters and the carried message as a discriminated union of its members with typed handlers, and both convert
// to and from GES messages.
internal sealed partial class GesTypeScriptModelEmitter
{
    // toMessage, fromMessage and the reads of a model message.
    private void MessageConversions(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields)
    {
        var name = type.Name;
        var arguments = fields.FindAll(field => !field.Tag);
        var tags = fields.FindAll(field => field.Tag);
        code.Blank();
        code.Line("/** Converts the record into its GES message: its arguments in declared order and the tags that are true. */");
        code.Open("toMessage(): GameEventScriptMessage {");
        var labels = string.Join(", ", arguments.ConvertAll(field => Quote(field.Field.Unlabeled ? "_" : field.Field.Name)));
        var values = string.Join(", ", arguments.ConvertAll(field => Encode(field.Value, name, "this." + Member(field.Base), "false")));
        if (tags.Count == 0) code.Line($"return {Support}.message({Quote(type.Declared)}, [{labels}], [{values}], []);");
        else
        {
            code.Line("const tags: string[] = [];");
            foreach (var tag in tags) code.Line($"if (this.{Member(tag.Base)}) tags.push({Quote(tag.Field.Name)});");
            code.Line($"return {Support}.message({Quote(type.Declared)}, [{labels}], [{values}], tags);");
        }

        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Reads a GES message `{type.Declared}` as `GesSchemaValues` encodes it: every argument in declared order with its label.");
        code.Line(" * @throws {@link GesWireError} with the code and path of the value path; another message is `wire.typeMismatch` at the empty path.");
        code.Line(" */");
        code.Line($"static fromMessage(message: GameEventScriptMessage): {name} {{");
        code.Line($"    return {name}.__readMessage(message, \"\");");
        code.Line("}");
        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __readMessage(message: GameEventScriptMessage, path: string): {name} {{");
        code.Line($"if (message.name !== {Quote(type.Declared)}) throw new GesWireError(GesWireError.typeMismatch, path);");
        code.Line($"{Support}.checkTags(message, [{string.Join(", ", tags.ConvertAll(tag => Quote(tag.Field.Name)))}], path);");
        code.Line("const count = message.arguments.count;");
        var read = new List<string>();
        for (var index = 0; index < arguments.Count; index++) read.Add(Argument(arguments[index], index, "count"));
        foreach (var tag in tags) read.Add($"GesValue.boolean(message.tags.includes({Quote(tag.Field.Name)}))");
        code.Line($"const values: GesValue[] = [{string.Join(", ", read)}];");
        code.Line($"if (count !== {N(arguments.Count)}) throw new GesWireError(GesWireError.typeMismatch, path);");
        code.Line($"return {name}.__read({Support}.recordOf({Quote(type.Declared)}, {name}.__names, values), path);");
        code.Close();
    }

    // The value of the argument at an index, checked for its label; the arguments before `count` are the ones to read.
    private static string Argument(GesModelPlanField field, int index, string count)
        => $"{Support}.argument(message, {N(index)}, {count}, {Quote(field.Field.Unlabeled ? "_" : field.Field.Name)}, {Support}.path(path, {Quote(field.Field.Name)}))";

    // The model of a message set: its members, the carried message as a discriminated union, typed handlers and the set's
    // class with its parameters.
    private void MessageSet(GesSchemaPlanner.Code code, GesModelType type)
    {
        var name = type.Name;
        var fields = GesModelPlanner.Fields(type);
        var memberType = name + "_Member";
        var caseType = name + "_Case";
        var handlers = name + "_Handlers";
        var names = new List<(string, string)>
        {
            ("constructor", "the generated member constructor"), ("equals", "the generated member equals"), ("toMessage", "the generated member toMessage"),
            ("message", "the carried message"), ("dispatch", "the generated member dispatch")
        };
        foreach (var field in fields) names.Add((Member(field.Base), "the parameter " + field.Field.Name));
        GesSchemaPlanner.Unique(name, names);
        var statics = new List<(string, string)>
        {
            ("schemaHash", "the schema hash"), ("__names", "the generated member __names"), ("__read", "the generated member __read"), ("fromMessage", "the generated member fromMessage"),
            ("__readMessage", "the generated member __readMessage"), ("dispatch", "the generated member dispatch")
        };
        foreach (var member in type.Members) statics.Add(("from" + member, "the creation from the member " + member));
        GesSchemaPlanner.Unique(name, statics);
        var cases = new List<(string, string)> { ("__message", "the generated member __message"), ("__read", "the generated member __read"), ("__equal", "the generated member __equal") };
        foreach (var member in type.Members) cases.Add((Member(member), "the member " + member));
        var others = new List<(GesModelType Other, List<string> Shared)>();
        foreach (var other in _layout.Types)
        {
            if (other.Kind != GesSchemaKind.Messages || other == type) continue;
            var shared = other.Members.FindAll(type.Members.Contains);
            if (shared.Count == 0) continue;
            others.Add((other, shared));
            cases.Add(("from" + other.Name, "the conversion from " + other.Name));
        }

        GesSchemaPlanner.Unique(caseType, cases);
        Declare(memberType, $"the members of the message set {type.Declared}");
        Declare(caseType, $"the carried message of the message set {type.Declared}");
        Declare(handlers, $"the handlers of the message set {type.Declared}");
        Declare(name, $"the message set {type.Declared}");

        code.Line($"/** The members of the message set `{type.Declared}`: the names of its messages. */");
        code.Line($"export type {memberType} = {string.Join(" | ", type.Members.ConvertAll(member => Quote(Member(member))))};");
        code.Blank();
        code.Line($"/** The message a `{name}` carries: one of its members, by `member`, with the member's model. */");
        code.Line($"export type {caseType} =");
        for (var index = 0; index < type.Members.Count; index++)
        {
            var member = type.Members[index];
            code.Line($"    | {{ readonly member: {Quote(Member(member))}; readonly value: {_layout.MemberType(member)} }}{(index == type.Members.Count - 1 ? ";" : "")}");
        }

        code.Blank();
        code.Line($"/** Creates and converts the messages a `{name}` carries. */");
        code.Open($"export const {caseType} = {{");
        foreach (var member in type.Members)
        {
            code.Line($"/** The message `{member}`. */");
            code.Open($"{Member(member)}(value: {_layout.MemberType(member)}): {caseType} {{");
            code.Line($"return {{ member: {Quote(Member(member))}, value }};");
            code.Close("},");
        }

        foreach (var (other, shared) in others)
        {
            code.Line($"/** Takes the message of a case of `{other.Name}` when this set has it as a member, else undefined; the parameters stay behind. */");
            code.Open($"from{other.Name}(other: {other.Name}_Case): {caseType} | undefined {{");
            code.Line("switch (other.member) {");
            foreach (var member in shared)
            {
                code.Line($"    case {Quote(Member(member))}:");
                code.Line($"        return {{ member: {Quote(Member(member))}, value: other.value }};");
            }

            if (shared.Count < other.Members.Count)
            {
                code.Line("    default:");
                code.Line("        return undefined;");
            }

            code.Line("}");
            code.Close("},");
        }

        code.Line("/** @internal */");
        code.Open($"__message(value: {caseType}): GameEventScriptMessage {{");
        code.Line("switch (value.member) {");
        foreach (var member in type.Members)
        {
            code.Line($"    case {Quote(Member(member))}:");
            code.Line("        return value.value.toMessage();");
        }

        code.Line("}");
        code.Close("},");
        code.Line("/** @internal */");
        code.Open($"__read(message: GameEventScriptMessage, path: string): {caseType} {{");
        code.Line("switch (message.name) {");
        foreach (var member in type.Members)
        {
            code.Line($"    case {Quote(member)}:");
            code.Line($"        return {{ member: {Quote(Member(member))}, value: {_layout.MemberType(member)}.__readMessage(message, path) }};");
        }

        code.Line("    default:");
        code.Line("        throw new GesWireError(GesWireError.typeMismatch, path);");
        code.Line("}");
        code.Close("},");
        code.Line("/** @internal */");
        code.Open($"__equal(left: {caseType}, right: {caseType}): boolean {{");
        code.Line("switch (left.member) {");
        foreach (var member in type.Members)
        {
            code.Line($"    case {Quote(Member(member))}:");
            code.Line($"        return right.member === {Quote(Member(member))} && left.value.equals(right.value);");
        }

        code.Line("}");
        code.Close("},");
        code.Close("};");
        code.Blank();
        code.Line($"/** The handlers of the messages a `{name}` carries, one per member, which `dispatch` calls. */");
        code.Open($"export interface {handlers}<__R> {{");
        foreach (var member in type.Members)
        {
            code.Line($"/** Handles the message `{member}`. */");
            // A bare `new` would be a construct signature.
            code.Line($"{(member == "New" ? "\"new\"" : Member(member))}(value: {_layout.MemberType(member)}, set: {name}): __R;");
        }

        code.Close();
        code.Blank();
        code.Line($"/** The model of the message set `{type.Declared}`: {(fields.Count > 0 ? "its parameters and " : "")}the message it carries, a plain value that is never encoded. */");
        code.Open($"export class {name} {{");
        code.Line($"/** The hash of the message set `{type.Declared}`, which wire code of it carries too; a test that compares it notices stale generated code. */");
        code.Line($"static readonly schemaHash: bigint = {GesTypeScriptEmitter.Hex64(type.Hash)};");
        FieldNames(code, type, fields);
        foreach (var field in fields)
        {
            code.Line($"/** `{Comment(field.Field.Name + ": " + GesModelPlanner.Describe(_layout, field.Field))}`. */");
            code.Line($"{Member(field.Base)}: {Type(field.Value, name)};");
        }

        code.Line("/** The carried message. */");
        code.Line($"message: {caseType};");
        Constructor(code, type, fields, caseType);
        var parameters = fields.Count > 0 ? ", fields: ConstructorParameters<typeof " + name + ">[1] = " + Empty(fields) : "";
        var required = fields.Exists(field => GesModelPlanner.Sibling(fields, field) is null && field.Field.Default is null && Zero(field.Value) is null && !field.Value.Nullable);
        if (required) parameters = ", fields: ConstructorParameters<typeof " + name + ">[1]";
        foreach (var member in type.Members)
        {
            code.Blank();
            code.Line($"/** Creates a set that carries the message `{member}`{(fields.Count > 0 ? ", with its parameters" : "")}. */");
            code.Open($"static from{member}(value: {_layout.MemberType(member)}{parameters}): {name} {{");
            code.Line($"return new {name}({{ member: {Quote(Member(member))}, value }}{(fields.Count > 0 ? ", fields" : "")});");
            code.Close();
        }

        Equality(code, name, fields, caseType);
        code.Blank();
        code.Line(fields.Count > 0
            ? $"/** Converts the set into its GES message `{type.Declared}`: its parameters, then the carried message as `message`. */"
            : "/** Converts the set into the GES message it carries. */");
        code.Open("toMessage(): GameEventScriptMessage {");
        if (fields.Count == 0) code.Line($"return {caseType}.__message(this.message);");
        else
        {
            var labels = fields.ConvertAll(field => Quote(field.Field.Unlabeled ? "_" : field.Field.Name));
            labels.Add("\"message\"");
            var values = fields.ConvertAll(field => Encode(field.Value, name, "this." + Member(field.Base), "false"));
            values.Add($"GesValue.message({caseType}.__message(this.message))");
            code.Line($"return {Support}.message({Quote(type.Declared)}, [{string.Join(", ", labels)}], [{string.Join(", ", values)}], []);");
        }

        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Reads a GES message of the message set `{type.Declared}` as `GesSchemaValues` encodes it{(fields.Count > 0 ? ": its parameters in declared order, then the carried message as `message`" : ": one of its members")}.");
        code.Line(" * @throws {@link GesWireError} with the code and path of the value path; another message is `wire.typeMismatch` at the empty path.");
        code.Line(" */");
        code.Line($"static fromMessage(message: GameEventScriptMessage): {name} {{");
        code.Line($"    return {name}.__readMessage(message, \"\");");
        code.Line("}");
        code.Blank();
        code.Line("/** Calls the handler of the carried message's member with the message and this set, and returns its result. */");
        code.Open($"dispatch<__R>(handlers: {handlers}<__R>): __R {{");
        code.Line("const carried = this.message;");
        code.Line("switch (carried.member) {");
        foreach (var member in type.Members)
        {
            code.Line($"    case {Quote(Member(member))}:");
            code.Line($"        return handlers.{Member(member)}(carried.value, this);");
        }

        code.Line("}");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Reads a GES message of this set and calls the handler of its member.");
        code.Line(" * @throws {@link GesWireError} for a message that does not convert, before any handler runs.");
        code.Line(" */");
        code.Line($"static dispatch<__R>(message: GameEventScriptMessage, handlers: {handlers}<__R>): __R {{");
        code.Line($"    return {name}.fromMessage(message).dispatch(handlers);");
        code.Line("}");
        code.Blank();
        code.Line("/** @internal */");
        code.Open($"static __readMessage(message: GameEventScriptMessage, path: string): {name} {{");
        if (fields.Count == 0) code.Line($"return new {name}({caseType}.__read(message, path));");
        else
        {
            // The envelope: the parameters in declared order, then the carried message as `message`; it carries no tags.
            code.Line($"if (message.name !== {Quote(type.Declared)}) throw new GesWireError(GesWireError.typeMismatch, path);");
            code.Line($"const [carried, last] = {Support}.envelope(message, path);");
            var read = new List<string>();
            for (var index = 0; index < fields.Count; index++) read.Add(Argument(fields[index], index, "last"));
            code.Line($"const values: GesValue[] = [{string.Join(", ", read)}];");
            code.Line($"if (last !== {N(fields.Count)}) throw new GesWireError(GesWireError.typeMismatch, path);");
            code.Line($"const held = {caseType}.__read(carried, {Support}.path(path, \"message\"));");
            code.Line($"return {name}.__read({Support}.recordOf({Quote(type.Declared)}, {name}.__names, values), path, held);");
        }

        code.Close();
        if (fields.Count > 0) ReadRecord(code, type, fields, caseType);
        code.Close();
        foreach (var field in fields) Declarations(code, field.Value, name, null);
    }
}
