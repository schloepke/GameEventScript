// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

// The Swift model messages and model message sets: a message is a struct of its arguments and a Boolean per tag, a set holds
// its parameters and the carried message as a case of its members, and both convert to and from GES messages.
extension GesSwiftModelEmitter {
    // The message a model names as a GesMessageModel, under its declared name.
    static func messageIdentity(_ code: inout Code, _ type: GesModelType, _ access: String) {
        code.line("/// The name of the message `\(type.declared)`, which its GES message has.")
        code.line("\(access)static let messageName = \(GesSchemaPlanner.literal(type.declared, swift: true))")
    }

    // toMessage, init(message:) and init(lenientMessage:) of a model message or set.
    static func messageConversions(_ code: inout Code, _ type: GesModelType, _ access: String, _ values: String, _ schemas: String) {
        let set = type.kind == .messages
        let what = set ? "message set" : "message"
        code.blank()
        code.line(
            set && !type.fields.isEmpty
                ? "/// Converts the set into its GES message `\(type.declared)`: its parameters, then the carried message as `message`."
                : set
                    ? "/// Converts the set into the GES message it carries."
                    : "/// Converts the record into its GES message: its arguments in declared order and the tags that are true."
        )
        code.line("\(access)func toMessage() -> GameEventScriptMessage { \(values).message(self) }")
        code.blank()
        code.line("/// Reads a GES message of the \(what) `\(type.declared)` as `GesSchemaValues` encodes it: every argument in declared order with")
        code.line("/// its label.")
        code.line("/// - Throws: `GesWireError` with the code and path of the value path; another message is `wire.typeMismatch` at the empty path.")
        code.line("\(access)init(message: GameEventScriptMessage) throws(GesWireError) { self = try \(values).read\(type.name)Message(message, \"\") }")
        code.blank()
        code.line("/// Reads a GES message of the \(what) `\(type.declared)` after completing it with the lenient read: arguments it leaves out")
        code.line("/// take their defaults or absence.")
        code.line("/// - Throws: `GesWireError` with the code and path of the value path, or `GesSchemaError` when the runtime no longer")
        code.line("///   parses the embedded schema sources.")
        code.line(
            "\(access)init(lenientMessage message: GameEventScriptMessage) throws { self = try Self(message: GesSchemaValues.completeMessage(\(schemas).\(member(type.name))(), message)) }"
        )
    }

    // The model of a message set: its parameters, the carried message as a case of its members and its conversions.
    static func messageSet(_ code: inout Code, _ layout: GesModelLayout, _ type: GesModelType, _ access: String, _ values: String, _ schemas: String) throws(GesGeneratorError) {
        let fields = GesModelPlanner.fields(type)
        var names: Names = []
        for field in fields {
            names.append((GesSchemaPlanner.camel(field.base), "the parameter " + field.field.name))
            nested(field.value, &names, field.field.name)
        }
        names.append(("schemaHash", "the generated member schemaHash"))
        names.append(("hashValue", "the Hashable member hashValue"))
        names.append(("hash", "the Hashable member hash(into:)"))
        names.append(("toMessage", "the generated member toMessage"))
        names.append(("message", "the generated member message"))
        // A set without parameters is the message it carries and has no name of its own.
        if !fields.isEmpty { names.append(("messageName", "the generated member messageName")) }
        names.append(("Case", GesSchemaPlanner.nestedTypeOrigin + "Case"))
        names.append(("Member", GesSchemaPlanner.nestedTypeOrigin + "Member"))
        try GesSchemaPlanner.unique(type.name, names, GesModelPlanner.topLevel(layout, swift: true))
        var cases: Names = [("selected", "the generated member selected"), ("hashValue", "the Hashable member hashValue"), ("hash", "the Hashable member hash(into:)")]
        for name in type.members { cases.append((GesSchemaPlanner.camel(name), "the case of the member " + name)) }
        try GesSchemaPlanner.unique(type.name + ".Case", cases)

        code.line("/// The model of the message set `\(type.name)`: \(!fields.isEmpty ? "its parameters and " : "")the message it carries, a plain value that is never encoded.")
        code.open("\(access)struct \(type.name): Hashable, Sendable, Codable\(fields.isEmpty ? "" : ", GesMessageModel") {")
        code.line("/// The hash of the message set `\(type.name)`, which wire code of it carries too; a test that compares it notices stale generated code.")
        code.line("\(access)static let schemaHash: UInt64 = 0x\(GesSchemaLayoutJson.hex(type.hash))")
        if !fields.isEmpty { messageIdentity(&code, type, access) }
        for field in fields {
            code.blank()
            code.line("/// `\(field.field.name): \(GesModelPlanner.describe(layout, field.field))`.")
            code.line("\(access)var \(member(field.base)): \(self.type(field.value))")
        }
        code.blank()
        code.line("/// The carried message.")
        code.line("\(access)var message: Case")
        code.blank()
        let siblings = fields.contains { GesModelPlanner.sibling(fields, $0) != nil }
        code.line(
            fields.isEmpty
                ? "/// Creates a set that carries a message."
                : "/// Creates a set that carries a message, with its parameters; an absent value defaults to nil, a list to empty and a parameter with a default to it\(siblings ? ", where nil takes the parameter it names" : "")."
        )
        var parameters = fields.map { field in
            if GesModelPlanner.sibling(fields, field) != nil { return "\(parameter(field.base)): \(plain(field.value))? = nil" }
            if let fallback = field.field.defaultValue { return "\(parameter(field.base)): \(self.type(field.value)) = \(native(layout, field.value, fallback))" }
            return "\(parameter(field.base)): \(self.type(field.value))\(defaultValue(field.value))"
        }
        parameters.append("_ message: Case")
        code.open("\(access)init(\(parameters.joined(separator: ", "))) {")
        for index in GesModelPlanner.readOrder(fields) {
            let field = fields[index]
            let fallback = GesModelPlanner.sibling(fields, field).map { " ?? self." + member(fields[$0].base) } ?? ""
            code.line("self.\(member(field.base)) = \(given(field.base))\(fallback)")
        }
        code.line("self.message = message")
        code.close()
        messageConversions(&code, type, access, values, schemas)
        code.blank()
        code.line("/// The members of the set, in declared order; the raw value is the message's name.")
        code.open("\(access)enum Member: String, Hashable, Sendable, Codable, CaseIterable\(tagProtocol(type.members.count)) {")
        for name in type.members {
            code.line("/// The message `\(name)`.")
            code.line("case \(member(name)) = \(GesSchemaPlanner.literal(name, swift: true))")
        }
        ordinal(&code, type.members.map { member($0) }, access, "member")
        code.close()
        code.blank()
        caseDeclaration(&code, layout, type, access)
        for field in fields { try declarations(&code, field.value, access) }
        code.close()
    }

    // The carried message of a set: an enum with a case per member and the conversions from the cases of other sets that share
    // members.
    private static func caseDeclaration(_ code: inout Code, _ layout: GesModelLayout, _ type: GesModelType, _ access: String) {
        code.line("/// The message a set carries: one case per member, holding the member's model.")
        code.open("\(access)enum Case: Hashable, Sendable, Codable {")
        for name in type.members {
            code.line("/// The message `\(name)`.")
            code.line("case \(member(name))(\(layout.memberType(name)))")
        }
        code.blank()
        code.line("/// The member the case holds.")
        code.open("\(access)var selected: Member {")
        code.line("switch self {")
        for name in type.members { code.line("case .\(member(name)): return .\(member(name))") }
        code.line("}")
        code.close()
        for other in layout.types {
            if other.kind != .messages || other.name == type.name { continue }
            let shared = other.members.filter { type.members.contains($0) }
            if shared.isEmpty { continue }
            code.blank()
            code.line("/// Takes the message of a case of `\(other.name).Case` when this set has it as a member, else nil; the parameters of the")
            code.line("/// sets stay behind.")
            code.open("\(access)init?(_ other: \(other.name).Case) {")
            code.line("switch other {")
            for name in shared { code.line("case .\(member(name))(let held): self = .\(member(name))(held)") }
            if shared.count < other.members.count { code.line("default: return nil") }
            code.line("}")
            code.close()
        }
        code.close()
    }

    // The values enum's conversion of a model message to and from a GES message. The message binds its values to a signature
    // and tags checked once, and passes each record argument as a lazy Record (specs/Schemas.md#lazy-model-values).
    static func messageValues(_ code: inout Code, _ layout: GesModelLayout, _ type: GesModelType, _ fields: [GesModelPlanField], _ helper: String, _ support: String, _ lazy: Set<String>) {
        let arguments = fields.filter { !$0.tag }
        let tags = fields.filter(\.tag)
        let name = literal(type.declared)
        let encoded = arguments.map { argument($0, type.name, "record", helper, support, lazy, layout) }
        code.blank()
        signature(&code, type, arguments.map { $0.field.unlabeled ? "_" : $0.field.name })
        for tag in tags {
            code.line("static let \(type.name)__Tag\(GesSchemaPlanner.pascal(tag.field.name)) = try! GesMessageTags([\(literal(tag.field.name))])")
        }
        code.blank()
        code.open("static func message(_ record: \(type.name)) -> GameEventScriptMessage {")
        if tags.isEmpty {
            code.line("\(type.name)__Signature.makeMessage([\(encoded.joined(separator: ", "))], tags: .empty)!")
        } else {
            code.line("var tags = GesMessageTags.empty")
            for tag in tags { code.line("if record.\(member(tag.base)) { tags = addTag(tags, \(type.name)__Tag\(GesSchemaPlanner.pascal(tag.field.name))) }") }
            code.line("return \(type.name)__Signature.makeMessage([\(encoded.joined(separator: ", "))], tags: tags)!")
        }
        code.close()
        code.blank()
        // The arguments in declared order with their labels and only declared tags, as encoding a message requires, read as the
        // Record of the model's fields.
        code.open("static func read\(type.name)Message(_ message: GameEventScriptMessage, _ path: String) throws(GesWireError) -> \(type.name) {")
        code.line("guard same(message.name, \(name)) else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }")
        if tags.isEmpty {
            code.line("guard message.tags.isEmpty else { throw GesWireError(code: GesWireError.unknownTag, path: path) }")
        } else {
            code.line(
                "for tag in message.tags where \(tags.map { "!same(tag, \(literal($0.field.name)))" }.joined(separator: " && ")) { throw GesWireError(code: GesWireError.unknownTag, path: path) }"
            )
        }
        code.line("let arguments = message.arguments")
        var values: [String] = []
        for (index, field) in arguments.enumerated() { values.append(argument(field, index, "arguments.count")) }
        for tag in tags { values.append(".boolean(hasTag(message, \(literal(tag.field.name))))") }
        code.line("let values: [GesValue] = [\(values.joined(separator: ", "))]")
        code.line("guard arguments.count == \(arguments.count) else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }")
        code.line("return try read\(type.name)(.record(typeName: \(name), keys: \(type.name)__Fields, values: values), path)")
        code.close()
    }

    // The signature of a model message or set envelope, checked once.
    private static func signature(_ code: inout Code, _ type: GesModelType, _ labels: [String]) {
        code.line("static let \(type.name)__Signature = try! GesMessageSignature(name: \(literal(type.declared)), parameters: [\(labels.map { literal($0) }.joined(separator: ", "))])")
    }

    // The value of an argument or parameter, as a lazy Record's source holds a field.
    private static func argument(
        _ field: GesModelPlanField,
        _ owner: String,
        _ holder: String,
        _ helper: String,
        _ support: String,
        _ lazy: Set<String>,
        _ layout: GesModelLayout
    ) -> String {
        lazyEncode(field.value, owner, holder + "." + member(field.base), helper, support, lazy, layout, "")
    }

    // Whether a value holds a record of a lazy schema directly, optionally or as the element of a List at any depth.
    private static func holdsLazy(_ value: GesModelPlanValue, _ lazy: Set<String>) -> Bool {
        switch value.kind {
        case .schema: return lazy.contains(value.model.schema)
        case .list: return holdsLazy(value.element!, lazy)
        default: return false
        }
    }

    // The value of a field of a lazy Record's source or of an argument (specs/Schemas.md#lazy-model-values): every record of a
    // lazy schema that it holds directly, optionally or as the element of a List at any depth as a lazy Record over a copy of
    // that record, through the schema's lazyValue when a computed field or a Nothing entry may need the eager Record; every other
    // value, Maps, unions and handle maps of records included, as its eager value. `scope` qualifies the values enum's members
    // where a source class calls them.
    private static func lazyEncode(
        _ value: GesModelPlanValue,
        _ owner: String,
        _ expression: String,
        _ helper: String,
        _ support: String,
        _ lazy: Set<String>,
        _ layout: GesModelLayout,
        _ scope: String,
        nullable: Bool = true
    ) -> String {
        guard holdsLazy(value, lazy) else { return encode(value, owner, expression, helper, support, nullable: nullable, plain: true, stored: "false") }
        if nullable && value.nullable { return "\(support).present(\(expression), { \(lazyEncode(value, owner, "$0", helper, support, lazy, layout, scope, nullable: false)) })" }
        if value.kind == .list { return ".list(\(expression).map { \(lazyEncode(value.element!, owner, "$0", helper, support, lazy, layout, scope)) })" }
        let schema = layout.type(value.model.schema)
        return schema.open || GesModelPlanner.checksLazy(schema) ? "\(scope)lazyValue(\(expression))" : "try! .record(\(scope)\(value.model.schema)__Source(\(expression)))"
    }

    // The value that a record's toGesValue gives: a lazy Record over a copy of the record, or, when a computed field gives
    // nothing, the eager Record, which keeps that field as a Nothing entry that a lazy Record cannot hold; also the eager
    // Record with the added fields of an open schema, which the shape of a lazy Record does not have.
    static func lazyValue(_ code: inout Code, _ type: GesModelType, _ reference: String, _ source: String) {
        code.open("static func lazyValue(_ record: \(reference)) -> GesValue {")
        if type.open { code.line("if record.addedFields.length > 0 { return value(record, stored: false) }") }
        if GesModelPlanner.checksLazy(type) {
            code.line("let source = \(source)(record)")
            code.line("guard source.complete else { return value(record, stored: false) }")
            code.line("return try! .record(source)")
        } else {
            code.line("\(type.open ? "return " : "")try! .record(\(source)(record))")
        }
        code.close()
        code.blank()
    }

    // The source of a schema's lazy Records: a copy of a record taken when its value or a message is built, which reading it
    // back gives as it is. Booleans, numbers and closed tags convert on each read; every other field converts once with the
    // copy, a nested record of a lazy schema into its own lazy Record over a copy of it, and the computed fields are evaluated
    // once with it. The shape is made once for the schema.
    static func sourceType(
        _ code: inout Code,
        _ layout: GesModelLayout,
        _ type: GesModelType,
        _ fields: [GesModelPlanField],
        _ reference: String,
        _ source: String,
        _ keys: String,
        _ helper: String,
        _ support: String,
        _ computed: GesComputedEmitter,
        _ lazy: Set<String>
    ) {
        let kinds = fields.map { "." + GesSchemaPlanner.camel(GesModelPlanner.sourceKindName($0.value)) } + type.computed.map { "." + GesSchemaPlanner.camel(GesModelPlanner.computedKindName($0)) }
        code.line("// A lazy Record of the schema: a copy of the record taken when its value or a message is built, whose Booleans,")
        code.line(
            type.computed.isEmpty
                ? "// numbers and closed tags convert on each read and whose other fields convert once with it."
                : "// numbers and closed tags convert on each read and whose other fields and computed fields convert once with it."
        )
        code.open("final class \(source): GesRecordSource {")
        code.line("static let recordShape = try! GesRecordShape(typeName: \(literal(type.declared)), fieldNames: \(helper).\(keys), fieldKinds: [\(kinds.joined(separator: ", "))])")
        code.blank()
        code.line("let record: \(reference)")
        code.line("let presentFieldCount: Int")
        for (index, field) in fields.enumerated() where GesModelPlanner.sourceKind(field.value) != .scalar { code.line("let value\(index): GesValue") }
        for index in type.computed.indices { code.line("private let computed\(index): GesValue") }
        code.blank()
        code.open("init(_ record: \(reference)) {")
        code.line("self.record = record")
        var required = type.computed.count
        var present: [String] = []
        for (index, field) in fields.enumerated() {
            let fieldMember = "record." + member(field.base)
            if GesModelPlanner.sourceKind(field.value) == .scalar {
                if field.value.nullable { present.append("if \(fieldMember) != nil { count += 1 }") } else { required += 1 }
            } else {
                code.line("value\(index) = \(lazyEncode(field.value, type.name, fieldMember, helper, support, lazy, layout, helper + "."))")
                present.append("if \(field.value.takesFailure ? "!(\(absent("value\(index)", true)))" : "!value\(index).isNothing") { count += 1 }")
            }
        }
        for (index, field) in type.computed.enumerated() {
            code.line("computed\(index) = \(computed.helper).gesValue(\(computed.valueOf("record", type.name, field)), .\(field.kind == .quantity || field.isSpatial ? field.unit.rawValue : "none"))")
        }
        if present.isEmpty {
            code.line("presentFieldCount = \(required)")
        } else {
            code.line("var count = \(required)")
            for line in present { code.line(line) }
            code.line("presentFieldCount = count")
        }
        code.close()
        code.blank()
        if GesModelPlanner.checksLazy(type) {
            let entries = GesModelPlanner.nothingEntries(type, fields).map {
                GesModelPlanner.sourceKind(fields[$0].value) == .scalar
                    ? "record.\(member(fields[$0].base)) != nil"
                    : fields[$0].value.takesFailure ? "!(\(absent("value\($0)", true)))" : "!value\($0).isNothing"
            }
            let complete = entries + type.computed.indices.map { "!computed\($0).isNothing" }
            code.line("// Whether every field that the Record keeps gives a value; the record's value is the eager Record otherwise.")
            code.line("var complete: Bool { \(complete.joined(separator: " && ")) }")
            code.blank()
        }
        code.line("var shape: GesRecordShape { Self.recordShape }")
        code.blank()
        code.open("func field(_ index: Int) -> GesValue {")
        code.line("switch index {")
        for (index, field) in fields.enumerated() {
            code.line(
                GesModelPlanner.sourceKind(field.value) == .scalar
                    ? "case \(index): \(encode(field.value, type.name, "record." + member(field.base), helper, support, plain: true))"
                    : "case \(index): value\(index)"
            )
        }
        for index in type.computed.indices { code.line("case \(fields.count + index): computed\(index)") }
        code.line("default: .nothing")
        code.line("}")
        code.close()
        code.close()
        code.blank()
    }

    // The value of the argument at an index, checked for its label; the arguments before `count` are the ones to read.
    private static func argument(_ field: GesModelPlanField, _ index: Int, _ count: String) -> String {
        "try argument(arguments, \(index), \(count), \(literal(field.field.unlabeled ? "_" : field.field.name)), fieldPath(path, \(literal(field.field.name))))"
    }

    // The values enum's conversion of a model set to and from the GES message it carries or its envelope.
    static func setValues(_ code: inout Code, _ layout: GesModelLayout, _ type: GesModelType, _ fields: [GesModelPlanField], _ helper: String, _ support: String, _ lazy: Set<String>) {
        let name = literal(type.declared)
        // Without parameters nothing precedes these functions in the type's section.
        if !fields.isEmpty {
            code.blank()
            signature(&code, type, fields.map { $0.field.unlabeled ? "_" : $0.field.name } + ["message"])
            code.blank()
        }
        code.open("static func message(_ value: \(type.name).Case) -> GameEventScriptMessage {")
        code.line("switch value {")
        for member in type.members { code.line("case .\(Self.member(member))(let held): return message(held)") }
        code.line("}")
        code.close()
        code.blank()
        code.open("static func message(_ set: \(type.name)) -> GameEventScriptMessage {")
        if fields.isEmpty {
            code.line("message(set.message)")
        } else {
            var encoded = fields.map { argument($0, type.name, "set", helper, support, lazy, layout) }
            encoded.append(".message(message(set.message))")
            code.line("\(type.name)__Signature.makeMessage([\(encoded.joined(separator: ", "))], tags: .empty)!")
        }
        code.close()
        code.blank()
        code.open("static func read\(type.name)Message(_ message: GameEventScriptMessage, _ path: String) throws(GesWireError) -> \(type.name) {")
        if fields.isEmpty {
            code.line("\(type.name)(try read\(type.name)Case(message, path))")
        } else {
            // The envelope: the parameters in declared order, then the carried message as `message`.
            code.line("guard same(message.name, \(name)) else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }")
            // The envelope carries no tags of its own; the carried message keeps its tags.
            code.line("guard message.tags.isEmpty else { throw GesWireError(code: GesWireError.unknownTag, path: path) }")
            code.line("let arguments = message.arguments")
            code.line("let last = arguments.count - 1")
            code.open("guard last >= 0, same(arguments.nameAt(last), \"message\") else {")
            code.line(
                "for index in 0..<arguments.count where same(arguments.nameAt(index), \"message\") { throw GesWireError(code: GesWireError.typeMismatch, path: fieldPath(path, \"message\")) }"
            )
            code.line("throw GesWireError(code: GesWireError.missingField, path: fieldPath(path, \"message\"))")
            code.close()
            code.line("guard let carried = arguments.valueAt(last).messageValue else { throw GesWireError(code: GesWireError.typeMismatch, path: fieldPath(path, \"message\")) }")
            var values: [String] = []
            for (index, field) in fields.enumerated() { values.append(argument(field, index, "last")) }
            code.line("let values: [GesValue] = [\(values.joined(separator: ", "))]")
            code.line("guard last == \(fields.count) else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }")
            code.line("let held = try read\(type.name)Case(carried, fieldPath(path, \"message\"))")
            code.line("return try read\(type.name)(.record(typeName: \(name), keys: \(type.name)__Fields, values: values), path, held)")
        }
        code.close()
        code.blank()
        code.open("static func read\(type.name)Case(_ message: GameEventScriptMessage, _ path: String) throws(GesWireError) -> \(type.name).Case {")
        for member in type.members {
            code.line("if same(message.name, \(literal(member))) { return .\(Self.member(member))(try read\(layout.memberType(member))Message(message, path)) }")
        }
        code.line("throw GesWireError(code: GesWireError.typeMismatch, path: path)")
        code.close()
    }

    // The helpers of the values enum that model messages and sets use. Names compare by their UTF-8 bytes, as GES compares
    // text by Unicode scalars rather than by canonical equivalence.
    static func messageHelpers(_ code: inout Code, _ tags: Bool) {
        code.blank()
        code.line("static func same(_ name: String, _ expected: String) -> Bool { name.utf8.elementsEqual(expected.utf8) }")
        code.blank()
        code.line("static func hasTag(_ message: GameEventScriptMessage, _ tag: String) -> Bool { message.tags.contains { same($0, tag) } }")
        if tags {
            code.blank()
            code.line("// The tags of a message with one more of its declared tags, each checked once.")
            code.open("static func addTag(_ tags: GesMessageTags, _ tag: GesMessageTags) -> GesMessageTags {")
            code.line("tags.isEmpty ? tag : try! GesMessageTags(Array(tags) + Array(tag))")
            code.close()
        }
        code.blank()
        code.line("// The value of the argument at an index with its declared label; only the arguments before `count` take part.")
        code.open(
            "static func argument(_ arguments: GesMessageArguments, _ index: Int, _ count: Int, _ label: String, _ path: String) throws(GesWireError) -> GesValue {"
        )
        code.line("guard index < count else { throw GesWireError(code: GesWireError.missingField, path: path) }")
        code.line("guard same(arguments.nameAt(index), label) else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }")
        code.line("return arguments.valueAt(index)")
        code.close()
    }

    // The schemas of the model messages and sets, which the lenient read completes messages against without binding them.
    static func schemasHolder(_ code: inout Code, _ layout: GesModelLayout, _ holder: String, _ schemaSet: GesSchemaSetReference?) {
        let types = layout.types.filter { $0.kind != .schema }
        code.blank()
        code.line("/// The schemas of the model messages and sets of this file, which the lenient read completes messages against.")
        code.open("enum \(holder) {")
        if schemaSet == nil {
            code.open("private static let __schemas = Result<GesSchemaSet, any Error> {")
            code.open(GesSchemaPlanner.parseCall(layout.isBuiltin, swift: true))
            for source in layout.sources {
                code.open("GesSchemaSource(name: \(literal(source.name)), text: [")
                for line in GesSchemaPlanner.lines(source.text) { code.line(literal(line) + ",") }
                code.close("].joined(separator: \"\\n\")),")
            }
            code.close("])")
            code.close()
        }
        let set = schemaSet.map { $0.qualified + ".set" } ?? "__schemas.get()"
        for type in types {
            code.blank()
            code.line("private static let __\(type.name) = Result<GesSchema, any Error> { try \(set).schema(\(literal(type.lookup))) }")
            code.blank()
            code.line("static func \(member(type.name))() throws -> GesSchema { try __\(type.name).get() }")
        }
        code.close()
    }
}
