// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// The TypeScript model messages and model message sets: a message is a class of its arguments and a Boolean per tag, a set
// holds its parameters and the carried message as a discriminated union of its members with typed handlers, and both convert
// to and from GES messages.
extension GesTypeScriptModelEmitter {
    // toMessage, fromMessage and the reads of a model message.
    func messageConversions(_ code: inout Code, _ type: GesModelType, _ fields: [GesModelPlanField]) {
        let name = type.name
        let support = Self.support
        let arguments = fields.filter { !$0.tag }
        let tags = fields.filter(\.tag)
        code.blank()
        code.line("/** Converts the record into its GES message: its arguments in declared order and the tags that are true. */")
        code.open("toMessage(): GameEventScriptMessage {")
        let labels = arguments.map { Self.quote($0.field.unlabeled ? "_" : $0.field.name) }.joined(separator: ", ")
        let values = arguments.map { encode($0.value, name, "this." + Self.member($0.base), "false") }.joined(separator: ", ")
        if tags.isEmpty {
            code.line("return \(support).message(\(Self.quote(type.declared)), [\(labels)], [\(values)], []);")
        } else {
            code.line("const tags: string[] = [];")
            for tag in tags { code.line("if (this.\(Self.member(tag.base))) tags.push(\(Self.quote(tag.field.name)));") }
            code.line("return \(support).message(\(Self.quote(type.declared)), [\(labels)], [\(values)], tags);")
        }
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Reads a GES message `\(type.declared)` as `GesSchemaValues` encodes it: every argument in declared order with its label.")
        code.line(" * @throws {@link GesWireError} with the code and path of the value path; another message is `wire.typeMismatch` at the empty path.")
        code.line(" */")
        code.line("static fromMessage(message: GameEventScriptMessage): \(name) {")
        code.line("    return \(name).__readMessage(message, \"\");")
        code.line("}")
        code.blank()
        code.line("/** @internal */")
        code.open("static __readMessage(message: GameEventScriptMessage, path: string): \(name) {")
        code.line("if (message.name !== \(Self.quote(type.declared))) throw new GesWireError(GesWireError.typeMismatch, path);")
        code.line("\(support).checkTags(message, [\(tags.map { Self.quote($0.field.name) }.joined(separator: ", "))], path);")
        code.line("const count = message.arguments.count;")
        var read: [String] = []
        for (index, argument) in arguments.enumerated() { read.append(Self.argument(argument, index, "count")) }
        for tag in tags { read.append("GesValue.boolean(message.tags.includes(\(Self.quote(tag.field.name))))") }
        code.line("const values: GesValue[] = [\(read.joined(separator: ", "))];")
        code.line("if (count !== \(Self.n(arguments.count))) throw new GesWireError(GesWireError.typeMismatch, path);")
        code.line("return \(name).__read(\(support).recordOf(\(Self.quote(type.declared)), \(name).__names, values), path);")
        code.close()
    }

    // The value of the argument at an index, checked for its label; the arguments before `count` are the ones to read.
    static func argument(_ field: GesModelPlanField, _ index: Int, _ count: String) -> String {
        "\(support).argument(message, \(n(index)), \(count), \(quote(field.field.unlabeled ? "_" : field.field.name)), \(support).path(path, \(quote(field.field.name))))"
    }

    // The model of a message set: its members, the carried message as a discriminated union, typed handlers and the set's
    // class with its parameters.
    func messageSet(_ code: inout Code, _ type: GesModelType) throws(GesGeneratorError) {
        let name = type.name
        let support = Self.support
        let fields = GesModelPlanner.fields(type)
        let memberType = name + "_Member"
        let caseType = name + "_Case"
        let handlers = name + "_Handlers"
        var names: [(name: String, origin: String)] = [
            ("constructor", "the generated member constructor"), ("equals", "the generated member equals"), ("toMessage", "the generated member toMessage"),
            ("message", "the carried message"), ("dispatch", "the generated member dispatch"),
        ]
        for field in fields { names.append((Self.member(field.base), "the parameter " + field.field.name)) }
        try GesSchemaPlanner.unique(name, names)
        var statics: [(name: String, origin: String)] = [
            ("schemaHash", "the schema hash"), ("__names", "the generated member __names"), ("__read", "the generated member __read"), ("fromMessage", "the generated member fromMessage"),
            ("__readMessage", "the generated member __readMessage"), ("dispatch", "the generated member dispatch"),
        ]
        for member in type.members { statics.append(("from" + member, "the creation from the member " + member)) }
        try GesSchemaPlanner.unique(name, statics)
        var cases: [(name: String, origin: String)] = [
            ("__message", "the generated member __message"), ("__read", "the generated member __read"), ("__equal", "the generated member __equal"),
        ]
        for member in type.members { cases.append((Self.member(member), "the member " + member)) }
        var others: [(other: GesModelType, shared: [String])] = []
        for other in layout.types {
            if other.kind != .messages || other.name == type.name { continue }
            let shared = other.members.filter { type.members.contains($0) }
            if shared.isEmpty { continue }
            others.append((other, shared))
            cases.append(("from" + other.name, "the conversion from " + other.name))
        }
        try GesSchemaPlanner.unique(caseType, cases)
        try declare(memberType, "the members of the message set \(type.declared)")
        try declare(caseType, "the carried message of the message set \(type.declared)")
        try declare(handlers, "the handlers of the message set \(type.declared)")
        try declare(name, "the message set \(type.declared)")

        code.line("/** The members of the message set `\(type.declared)`: the names of its messages. */")
        code.line("export type \(memberType) = \(type.members.map { Self.quote(Self.member($0)) }.joined(separator: " | "));")
        code.blank()
        code.line("/** The message a `\(name)` carries: one of its members, by `member`, with the member's model. */")
        code.line("export type \(caseType) =")
        for (index, member) in type.members.enumerated() {
            code.line("    | { readonly member: \(Self.quote(Self.member(member))); readonly value: \(layout.memberType(member)) }\(index == type.members.count - 1 ? ";" : "")")
        }
        code.blank()
        code.line("/** Creates and converts the messages a `\(name)` carries. */")
        code.open("export const \(caseType) = {")
        for member in type.members {
            code.line("/** The message `\(member)`. */")
            code.open("\(Self.member(member))(value: \(layout.memberType(member))): \(caseType) {")
            code.line("return { member: \(Self.quote(Self.member(member))), value };")
            code.close("},")
        }
        for (other, shared) in others {
            code.line("/** Takes the message of a case of `\(other.name)` when this set has it as a member, else undefined; the parameters stay behind. */")
            code.open("from\(other.name)(other: \(other.name)_Case): \(caseType) | undefined {")
            code.line("switch (other.member) {")
            for member in shared {
                code.line("    case \(Self.quote(Self.member(member))):")
                code.line("        return { member: \(Self.quote(Self.member(member))), value: other.value };")
            }
            if shared.count < other.members.count {
                code.line("    default:")
                code.line("        return undefined;")
            }
            code.line("}")
            code.close("},")
        }
        code.line("/** @internal */")
        code.open("__message(value: \(caseType)): GameEventScriptMessage {")
        code.line("switch (value.member) {")
        for member in type.members {
            code.line("    case \(Self.quote(Self.member(member))):")
            code.line("        return value.value.toMessage();")
        }
        code.line("}")
        code.close("},")
        code.line("/** @internal */")
        code.open("__read(message: GameEventScriptMessage, path: string): \(caseType) {")
        code.line("switch (message.name) {")
        for member in type.members {
            code.line("    case \(Self.quote(member)):")
            code.line("        return { member: \(Self.quote(Self.member(member))), value: \(layout.memberType(member)).__readMessage(message, path) };")
        }
        code.line("    default:")
        code.line("        throw new GesWireError(GesWireError.typeMismatch, path);")
        code.line("}")
        code.close("},")
        code.line("/** @internal */")
        code.open("__equal(left: \(caseType), right: \(caseType)): boolean {")
        code.line("switch (left.member) {")
        for member in type.members {
            code.line("    case \(Self.quote(Self.member(member))):")
            code.line("        return right.member === \(Self.quote(Self.member(member))) && left.value.equals(right.value);")
        }
        code.line("}")
        code.close("},")
        code.close("};")
        code.blank()
        code.line("/** The handlers of the messages a `\(name)` carries, one per member, which `dispatch` calls. */")
        code.open("export interface \(handlers)<__R> {")
        for member in type.members {
            code.line("/** Handles the message `\(member)`. */")
            // A bare `new` would be a construct signature.
            let handler = member == "New" ? "\"new\"" : Self.member(member)
            code.line("\(handler)(value: \(layout.memberType(member)), set: \(name)): __R;")
        }
        code.close()
        code.blank()
        code.line("/** The model of the message set `\(type.declared)`: \(fields.isEmpty ? "" : "its parameters and ")the message it carries, a plain value that is never encoded. */")
        code.open("export class \(name) {")
        code.line("/** The hash of the message set `\(type.declared)`, which wire code of it carries too; a test that compares it notices stale generated code. */")
        code.line("static readonly schemaHash: bigint = \(GesTypeScriptEmitter.hex64(type.hash));")
        Self.fieldNames(&code, type, fields)
        for field in fields {
            code.line("/** `\(Self.comment(field.field.name + ": " + GesModelPlanner.describe(layout, field.field)))`. */")
            code.line("\(Self.member(field.base)): \(self.type(field.value, name));")
        }
        code.line("/** The carried message. */")
        code.line("message: \(caseType);")
        constructor(&code, type, fields, caseType)
        var parameters = fields.isEmpty ? "" : ", fields: ConstructorParameters<typeof " + name + ">[1] = " + Self.empty(fields)
        let required = fields.contains { GesModelPlanner.sibling(fields, $0) == nil && $0.field.defaultValue == nil && Self.zero($0.value) == nil && !$0.value.nullable }
        if required { parameters = ", fields: ConstructorParameters<typeof " + name + ">[1]" }
        for member in type.members {
            code.blank()
            code.line("/** Creates a set that carries the message `\(member)`\(fields.isEmpty ? "" : ", with its parameters"). */")
            code.open("static from\(member)(value: \(layout.memberType(member))\(parameters)): \(name) {")
            code.line("return new \(name)({ member: \(Self.quote(Self.member(member))), value }\(fields.isEmpty ? "" : ", fields"));")
            code.close()
        }
        equality(&code, name, fields, caseType)
        code.blank()
        code.line(
            fields.isEmpty
                ? "/** Converts the set into the GES message it carries. */"
                : "/** Converts the set into its GES message `\(type.declared)`: its parameters, then the carried message as `message`. */"
        )
        code.open("toMessage(): GameEventScriptMessage {")
        if fields.isEmpty {
            code.line("return \(caseType).__message(this.message);")
        } else {
            var labels = fields.map { Self.quote($0.field.unlabeled ? "_" : $0.field.name) }
            labels.append("\"message\"")
            var values = fields.map { encode($0.value, name, "this." + Self.member($0.base), "false") }
            values.append("GesValue.message(\(caseType).__message(this.message))")
            code.line("return \(support).message(\(Self.quote(type.declared)), [\(labels.joined(separator: ", "))], [\(values.joined(separator: ", "))], []);")
        }
        code.close()
        code.blank()
        code.line("/**")
        code.line(
            " * Reads a GES message of the message set `\(type.declared)` as `GesSchemaValues` encodes it\(fields.isEmpty ? ": one of its members" : ": its parameters in declared order, then the carried message as `message`")."
        )
        code.line(" * @throws {@link GesWireError} with the code and path of the value path; another message is `wire.typeMismatch` at the empty path.")
        code.line(" */")
        code.line("static fromMessage(message: GameEventScriptMessage): \(name) {")
        code.line("    return \(name).__readMessage(message, \"\");")
        code.line("}")
        code.blank()
        code.line("/** Calls the handler of the carried message's member with the message and this set, and returns its result. */")
        code.open("dispatch<__R>(handlers: \(handlers)<__R>): __R {")
        code.line("const carried = this.message;")
        code.line("switch (carried.member) {")
        for member in type.members {
            code.line("    case \(Self.quote(Self.member(member))):")
            code.line("        return handlers.\(Self.member(member))(carried.value, this);")
        }
        code.line("}")
        code.close()
        code.blank()
        code.line("/**")
        code.line(" * Reads a GES message of this set and calls the handler of its member.")
        code.line(" * @throws {@link GesWireError} for a message that does not convert, before any handler runs.")
        code.line(" */")
        code.line("static dispatch<__R>(message: GameEventScriptMessage, handlers: \(handlers)<__R>): __R {")
        code.line("    return \(name).fromMessage(message).dispatch(handlers);")
        code.line("}")
        code.blank()
        code.line("/** @internal */")
        code.open("static __readMessage(message: GameEventScriptMessage, path: string): \(name) {")
        if fields.isEmpty {
            code.line("return new \(name)(\(caseType).__read(message, path));")
        } else {
            // The envelope: the parameters in declared order, then the carried message as `message`; it carries no tags.
            code.line("if (message.name !== \(Self.quote(type.declared))) throw new GesWireError(GesWireError.typeMismatch, path);")
            code.line("const [carried, last] = \(support).envelope(message, path);")
            var read: [String] = []
            for (index, field) in fields.enumerated() { read.append(Self.argument(field, index, "last")) }
            code.line("const values: GesValue[] = [\(read.joined(separator: ", "))];")
            code.line("if (last !== \(Self.n(fields.count))) throw new GesWireError(GesWireError.typeMismatch, path);")
            code.line("const held = \(caseType).__read(carried, \(support).path(path, \"message\"));")
            code.line("return \(name).__read(\(support).recordOf(\(Self.quote(type.declared)), \(name).__names, values), path, held);")
        }
        code.close()
        if !fields.isEmpty { readRecord(&code, type, fields, caseType) }
        code.close()
        for field in fields { try declarations(&code, field.value, name, nil) }
    }
}
