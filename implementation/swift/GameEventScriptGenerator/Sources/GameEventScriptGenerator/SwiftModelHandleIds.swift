// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The Swift members of a handle whose id holds several values (specs/Schemas.md#ids-of-several-values), as the C# struct's: it
// holds the canonical text in idText, builds from the elements of a set, the value of any id or a checked text, and gives them
// back through the runtime handle type of the embedded sources.
extension GesSwiftModelEmitter {
    // The holder of the schema set whose handle types convert ids of several values, where no schema set of the generation does.
    static func idTypesHolder(_ suffix: String) -> String { "__GesIdTypes" + suffix }

    // Whether a generation declares a handle with an id of several values.
    static func holdsIdValues(_ handles: [GesModelHandle]) -> Bool { handles.contains { $0.idValues != nil } }

    // The embedded sources, parsed when a handle first converts an id.
    static func idTypes(_ code: inout Code, _ holder: String, _ sources: [GesSchemaSource], _ builtin: Bool, _ shared: Bool) {
        code.blank()
        code.line("/// The schema sources of \(shared ? "the generated files" : "this file"), whose handle types convert ids of several values.")
        code.open("\(shared ? "" : "private ")enum \(holder) {")
        code.line("// Cannot fail: the generator read the same sources.")
        code.open("static let set = try! \(GesSchemaPlanner.parseCall(builtin, swift: true).dropFirst("try ".count))")
        for source in sources {
            code.open("GesSchemaSource(name: \(GesSchemaPlanner.literal(source.name, swift: true)), text: [")
            for line in GesSchemaPlanner.lines(source.text) { code.line(GesSchemaPlanner.literal(line, swift: true) + ",") }
            code.close("].joined(separator: \"\\n\")),")
        }
        code.close("])")
        code.close()
    }

    // The initializers from the elements of a set, the value of any id and a checked text, the typed id of a set, the value of
    // any id and the check of a text.
    static func idInitializers(_ code: inout Code, _ name: String, _ handle: GesModelHandle, _ ids: GesModelIdValues, _ version: String?, _ access: String) {
        let parameter = version.map { ", version: \($0)? = nil" } ?? ""
        let argument = version == nil ? "" : ", version: version"
        let element = idElementType(ids)
        if ids.isSet {
            code.line("/// Creates a handle from the elements of its id, a set whose order and repeats do not count; the handle holds the canonical text.")
            code.line("///")
            code.line("/// - Parameters:")
            code.line("///   - id: The elements.")
            if version != nil { code.line("///   - version: The version, or nil for none.") }
            code.line("/// - Throws: `GesApiError.invalidArgument` when the id does not take the elements, for example more different ones than its maximum.")
            code.open("\(access)init(id: [\(element)]\(parameter)) throws(GesApiError) {")
            if ids.element == .tag {
                code.line("var items: [GesValue] = []")
                code.line("items.reserveCapacity(id.count)")
                code.open("for item in id {")
                code.line("guard let value = try? GesValue.tag(item) else { throw .invalidArgument(\"'\\(item)' is no tag name.\") }")
                code.line("items.append(value)")
                code.close()
                code.line("self.init(uncheckedId: try Self.canonical(.list(items))\(argument))")
            } else {
                code.line("self.init(uncheckedId: try Self.canonical(.list(id.map { \(idElementValue(ids)) }))\(argument))")
            }
            code.close()
            code.blank()
        }

        code.line(
            ids.isSet
                ? "/// Creates a handle from the value of its id, a List whose order and repeats do not count; the handle holds the canonical text."
                : "/// Creates a handle from the value of its id, a `:\(ids.record)` or a Map of its fields, whose defaults are filled in; the handle holds the canonical text."
        )
        code.line("///")
        code.line("/// - Parameters:")
        code.line("///   - idValue: The value.")
        if version != nil { code.line("///   - version: The version, or nil for none.") }
        code.line("/// - Throws: `GesApiError.invalidArgument` when the id does not take the value.")
        code.open("\(access)init(idValue: GesValue\(parameter)) throws(GesApiError) {")
        code.line("self.init(uncheckedId: try Self.canonical(idValue)\(argument))")
        code.close()
        code.blank()
        code.line("/// Creates a handle from the canonical text of its id; only that text names the object.")
        code.line("///")
        code.line("/// - Parameters:")
        code.line("///   - idText: The canonical text.")
        if version != nil { code.line("///   - version: The version, or nil for none.") }
        code.line("/// - Throws: `GesApiError.invalidArgument` when the text is no canonical text of an id of the type.")
        code.open("\(access)init(idText: String\(parameter)) throws(GesApiError) {")
        code.line("guard Self.isIdText(idText) else { throw .invalidArgument(\(GesSchemaPlanner.literal("The text is no id of @" + handle.name + ".", swift: true))) }")
        code.line("self.init(uncheckedId: idText\(argument))")
        code.close()
        code.blank()
        if ids.isSet {
            code.line("/// The elements of the id in order\(ids.element == .quantized ? ", each rounded to its step" : ""), read from the text on each call.")
            code.line("\(access)var id: [\(element)] { idValue.asList.map { $0.\(element == "String" ? "asText" : element == "Int64" ? "asInteger" : "asNumber") } }")
            code.blank()
        }

        let declarer = GesSchemaPlanner.literal(ids.declarer, swift: true)
        code.line(ids.isSet ? "/// The value of the id: the sorted List its text stands for." : "/// The value of the id: the `:\(ids.record)` its text stands for, whose absent fields are nothing.")
        code.line("// Cannot fail: the text is an id of the type.")
        code.line("\(access)var idValue: GesValue { try! Self.idType.idValue(GesHandle(typeName: \(declarer), id: .text(idText))) }")
        code.blank()
        code.line("/// Whether a text is the canonical text of an id of the type, the only text that is one.")
        code.line("\(access)static func isIdText(_ text: String) -> Bool { idType.id!.takes(.text(text)) }")
        code.blank()
        code.open("private static func canonical(_ value: GesValue) throws(GesApiError) -> String {")
        code.line("do { return try idType.handle(value).id.asText } catch let error as GesApiError { throw error } catch { throw .invalidArgument(\"\\(error)\") }")
        code.close()
    }

    // The type that converts the id, declared once per handle type.
    static func idType(_ code: inout Code, _ ids: GesModelIdValues, _ idTypes: String) {
        code.blank()
        code.line("// Cannot fail: the generator read the same handle type.")
        code.line("private static let idType = try! \(idTypes).handleType(\(GesSchemaPlanner.literal(ids.declarer, swift: true)))")
    }

    // The Swift type of an element of a set: a Text or a tag's name, an integer, or a binary64 (a Percentage's ratio).
    private static func idElementType(_ ids: GesModelIdValues) -> String {
        switch ids.element {
        case .text, .tag: "String"
        case .integer: "Int64"
        default: "Double"
        }
    }

    private static func idElementValue(_ ids: GesModelIdValues) -> String {
        let unit = GesSchemaLayoutBuilder.unitName(ids.elementType, ids.unit)
        let withUnit = unit == "none" ? "" : ", unit: ." + unit
        switch ids.element {
        case .text: return "GesValue.text($0)"
        case .integer: return "GesValue.integer($0\(withUnit))"
        default: return ids.elementType == .percentage ? "GesValue.percentage($0)" : "GesValue.float($0\(withUnit))"
        }
    }
}
