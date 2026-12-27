// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// TypeScript files: ES modules without namespaces. Each file imports exactly the names it uses, so that strict compilers
// with unused-import checks accept it: the runtime's and the network's from their packages, and in split output the
// declarations of other files from those files.
extension GesCodeFiles {
    // The exports of @gameeventscript/runtime that generated code may name.
    private static let runtimeNames = [
        "GameEventScriptMessage", "GesApiError", "GesBitReader", "GesBitWriter", "GesBox", "GesBytecodeTypeKind", "GesClock", "GesDate", "GesDateTime", "GesDisc", "GesDuration", "GesHandle",
        "GesHandlerSet", "GesInstant", "GesLayoutHandleType", "GesMessageArgument", "GesMessageSignature", "GesModelFailure", "GesPoint", "GesPoly", "GesQuantityUnit", "GesSchemaLayout", "GesTime", "GesTypeReference",
        "GesValue", "GesValueMap", "GesVector", "GesWireError", "GesWireRules", "GesYearMonth", "GesYearWeek",
    ]

    // The exports of @gameeventscript/runtime/handle-id that generated code names, each under a private name.
    private static let handleIdNames = ["createHandle as __gesCreateHandle", "idValue as __gesIdValue"]

    // The exports of @gameeventscript/runtime/time that the numeric parts of date and time values in computed fields name, each
    // under a private name.
    private static let timeNames = ["dayOfYear as __gesDayOfYear", "days as __gesDays", "week as __gesWeek", "weekYear as __gesWeekYear", "weekday as __gesWeekday"]

    // The exports of @gameeventscript/network that generated code may name.
    private static let networkNames = [
        "GesBoundNetwork", "GesNetworkCache", "GesNetworkClientEnd", "GesNetworkConnection", "GesNetworkConnector", "GesNetworkEndEvent", "GesNetworkOptions",
        "GesNetworkSecurity", "GesNetworkSendStatus", "GesStoreEntry",
    ]

    // The imported names that are types only, which an import marks with `type` for compilers with verbatimModuleSyntax.
    private static let typeOnlyNames: Set<String> = ["GesClock", "GesLayoutHandleType", "GesModelFailure", "GesNetworkConnector", "GesNetworkEndEvent", "GesNetworkSecurity", "GesNetworkSendStatus"]

    // The names that generated TypeScript must not declare, since it imports them.
    static func typeScriptImported() -> [String] { runtimeNames + networkNames }

    static func typeScriptSingle(_ document: GesCodeDocument) throws -> String {
        let body = try typeScriptBody(document.units)
        return document.header + typeScriptImports(body, [], [:], [], nil) + body
    }

    // Each file with the imports of what it names: the shared file first when it holds anything, then one per group.
    static func typeScriptFiles(_ document: GesCodeDocument, _ shared: String, _ sharedUnits: [GesCodeUnit], _ groups: [(name: String, units: [GesCodeUnit])]) throws -> [GesGeneratedFile] {
        var bodies: [(name: String, body: String)] = []
        if !sharedUnits.isEmpty { bodies.append((shared, try typeScriptBody(sharedUnits))) }
        for group in groups { bodies.append((group.name, try typeScriptBody(group.units))) }
        // The declared names in the order of their first declaration, with the file that declares them.
        var order: [String] = []
        var declaredBy: [String: String] = [:]
        var values: Set<String> = []
        for (name, body) in bodies {
            for (declared, type) in typeScriptDeclared(body) {
                if declaredBy[declared] == nil {
                    declaredBy[declared] = name
                    order.append(declared)
                }
                if !type { values.insert(declared) }
            }
        }
        var files: [GesGeneratedFile] = []
        for (name, body) in bodies {
            files.append(GesGeneratedFile(name, header(document) + typeScriptImports(body, order, declaredBy, values, name) + body))
        }
        return files
    }

    // The units, one blank line apart, at file level.
    private static func typeScriptBody(_ units: [GesCodeUnit]) throws -> String {
        var code = GesSchemaPlanner.Code()
        try self.units(&code, units)
        return code.text
    }

    // The import lines, then a blank line; none when the body names nothing of another module.
    // A name that another file declares only as a type is imported with `type`, as are the runtime's types.
    private static func typeScriptImports(_ body: String, _ order: [String], _ declaredBy: [String: String], _ values: Set<String>, _ file: String?) -> String {
        let used = typeScriptIdentifiers(body)
        var own: Set<String> = []
        for (name, _) in typeScriptDeclared(body) { own.insert(name) }
        var text = ""
        importLine(&text, runtimeNames.filter { used.contains($0) }.map(typed), "@gameeventscript/runtime")
        // Handles of ids of several values convert through the entry point handle-id, under names no schema declares.
        importLine(&text, handleIdNames.filter { used.contains(String($0.split(separator: " ").last!)) }, "@gameeventscript/runtime/handle-id")
        importLine(&text, timeNames.filter { used.contains(String($0.split(separator: " ").last!)) }, "@gameeventscript/runtime/time")
        importLine(&text, networkNames.filter { used.contains($0) }.map(typed), "@gameeventscript/network")
        var others: [String: [String]] = [:]
        for name in order {
            let owner = declaredBy[name]!
            if owner == file || own.contains(name) || !used.contains(name) { continue }
            others[owner, default: []].append(values.contains(name) ? name : "type " + name)
        }
        for owner in others.keys.sorted(by: GesText.scalarLess) {
            let names = others[owner]!.sorted { GesText.scalarLess(bare($0), bare($1)) }
            importLine(&text, names, "./" + String(owner.dropLast(3)) + ".js")
        }
        return text.isEmpty ? "" : text + "\n"
    }

    private static func typed(_ name: String) -> String { typeOnlyNames.contains(name) ? "type " + name : name }

    private static func bare(_ name: String) -> String { name.hasPrefix("type ") ? String(name.dropFirst(5)) : name }

    private static func importLine(_ text: inout String, _ names: [String], _ module: String) {
        if names.isEmpty { return }
        text += "import { " + names.joined(separator: ", ") + " } from \"" + module + "\";\n"
    }

    // Whether a UTF-16 unit is a letter or, with digits, a letter or a decimal digit, as .NET's char tests classify it.
    private static func letter(_ scalar: Unicode.Scalar, digits: Bool) -> Bool {
        if scalar.value > 0xFFFF { return false }
        switch scalar.properties.generalCategory {
        case .uppercaseLetter, .lowercaseLetter, .titlecaseLetter, .modifierLetter, .otherLetter: return true
        case .decimalNumber: return digits
        default: return false
        }
    }

    private static func identifierPart(_ scalar: Unicode.Scalar) -> Bool { letter(scalar, digits: true) || scalar == "_" || scalar == "$" }

    // The names a body declares at file level: every exported class, type, interface, function and constant, and whether the
    // declaration is a type only.
    private static func typeScriptDeclared(_ body: String) -> [(name: String, type: Bool)] {
        var declared: [(name: String, type: Bool)] = []
        for line in body.split(separator: "\n", omittingEmptySubsequences: false) {
            guard line.hasPrefix("export ") else { continue }
            var rest = line.dropFirst(7)
            if rest.hasPrefix("abstract ") { rest = rest.dropFirst(9) }
            for keyword in ["class ", "type ", "interface ", "function ", "const "] {
                if !rest.hasPrefix(keyword) { continue }
                let scalars = Array(rest.unicodeScalars.dropFirst(keyword.count))
                var end = 0
                while end < scalars.count && identifierPart(scalars[end]) { end += 1 }
                if end > 0 {
                    var name = String.UnicodeScalarView()
                    name.append(contentsOf: scalars[0..<end])
                    declared.append((String(name), keyword == "type " || keyword == "interface "))
                }
                break
            }
        }
        return declared
    }

    // The identifiers of code outside comments and string literals.
    private static func typeScriptIdentifiers(_ body: String) -> Set<String> {
        var names: Set<String> = []
        let text = Array(body.unicodeScalars)
        var index = 0
        while index < text.count {
            let character = text[index]
            if character == "/" && index + 1 < text.count && text[index + 1] == "/" {
                while index < text.count && text[index] != "\n" { index += 1 }
                continue
            }
            if character == "/" && index + 1 < text.count && text[index + 1] == "*" {
                var end = index + 2
                while end + 1 < text.count && !(text[end] == "*" && text[end + 1] == "/") { end += 1 }
                index = end + 1 < text.count ? end + 2 : text.count
                continue
            }
            if character == "\"" || character == "'" || character == "`" {
                index += 1
                while index < text.count && text[index] != character {
                    if text[index] == "\\" { index += 1 }
                    index += 1
                }
                index += 1
                continue
            }
            if letter(character, digits: false) || character == "_" || character == "$" {
                let start = index
                while index < text.count && identifierPart(text[index]) { index += 1 }
                // A member after a dot is no free name.
                if start == 0 || text[start - 1] != "." {
                    var name = String.UnicodeScalarView()
                    name.append(contentsOf: text[start..<index])
                    names.insert(String(name))
                }
                continue
            }
            index += 1
        }
        return names
    }
}
