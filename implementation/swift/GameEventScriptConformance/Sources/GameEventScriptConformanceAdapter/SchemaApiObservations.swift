// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Network) @_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Reads schema sources and binds them, then encodes, decodes and checks documents as a case requests.
enum SchemaApiObservations {
    /// Whether the owner of a store shows an entry with the given state and handle to a party with the given values.
    private static func visible(_ network: GesBoundNetwork, _ input: Input) throws -> Bool {
        guard let store = network.findStore(input["store"]?.stringValue ?? "") else { throw ConformanceExecutionError.invalidInput("The network has no such store.") }
        var party = GesValue.nothing
        if let raw = input["party"], raw != .null { party = try RuntimeValues.decode(raw) }
        guard let handle = try RuntimeValues.decode(input.required("self")).handleValue else { throw ConformanceExecutionError.invalidInput("self is a handle.") }
        return try GesSchemaValues.isVisible(store, state: RuntimeValues.decode(input.required("state")), handle: handle, partyValues: party)
    }

    static func run(_ input: Input) throws -> [String: Any] {
        var result: [String: Any] = [:]
        do {
            let sources = (input["sources"]?.arrayValue ?? []).enumerated().map { GesSchemaSource(name: "schema\($0.offset).gess", text: $0.element.stringValue ?? "") }
            let set = try GesSchemaSet(sources: sources)
            if input["extensions"]?.boolValue == true { result["extensions"] = set.extensions.map(describe) }
            if input["externals"]?.boolValue == true { result["externals"] = set.externalTypes.map(describe) }
            if input["importSets"]?.boolValue == true {
                result["importSets"] = set.importSets.map { ["module": $0.module, "name": $0.name, "imports": $0.imports, "open": $0.open] as [String: Any] }
            }
            if input["modules"]?.boolValue == true { result["modules"] = modules(set) }
            if let checks = input["checkExtensions"]?.arrayValue { result["extensionIssues"] = try checks.map { try checkExtensions(set, $0) } }
            if let checks = input["checkExternalTypes"]?.arrayValue { result["externalIssues"] = try checks.map { try checkExternalTypes(set, $0) } }
            if input["checkImportSets"]?.boolValue == true { result["importSetIssues"] = set.checkImportSets().map(describe) }
            if input["format"]?.boolValue == true { result["formatted"] = sources.map { GesSchemaFormatter.print(GesSchemaSourceReader.read($0.text)) } }
            let parameters = GesSchemaParameters()
            for parameter in input["parameters"]?.arrayValue ?? [] {
                let name = parameter["name"]?.stringValue ?? ""
                if let literal = parameter["literal"]?.stringValue {
                    try parameters.with(name, literal: literal)
                } else if let raw = parameter["value"] {
                    let value = try RuntimeValues.decode(raw)
                    if let integer = value.integerValue {
                        parameters.with(name, integer, unit: value.unit)
                    } else {
                        try parameters.with(name, value.floatValue ?? value.asNumber, unit: value.unit)
                    }
                }
            }
            let root = input["root"]?.stringValue
            if let root {
                let schema = try set.schema(root)
                result["canonical"] = schema.canonicalForm
                result["hash"] = hex(schema.hash)
                if input["describe"]?.boolValue == true { result["description"] = describe(schema) }
                if let messages = input["checkMessages"]?.arrayValue { result["messageIssues"] = try messages.map { try checkMessage(schema, $0, parameters) } }
            }
            if let name = input["network"]?.stringValue {
                let network = try set.network(name).bind(parameters: parameters)
                result["network"] = ["canonical": network.canonicalForm, "hash": hex(network.hash)]
                if let visible = input["visible"], visible.objectValue != nil { result["visible"] = try self.visible(network, visible) }
            }
            if let name = input["handle"]?.stringValue {
                let handle = try set.handleType(name)
                // The owner's policy appears only when a clause changes it from rejecting conflicts and allowing overwrites.
                var observed: [String: Any] = ["canonical": handle.canonicalForm, "hash": hex(handle.hash)]
                if handle.conflicts == .keep || handle.forbidsOverwrite {
                    observed["changes"] = ["conflicts": handle.conflicts == .keep ? "keep" : "reject", "maxConflicts": handle.maxConflicts, "forbidsOverwrite": handle.forbidsOverwrite] as [String: Any]
                }
                // As does what happens to a keyed type's entries when their root is removed, unless they stay.
                if handle.isKeyed && handle.onRemove != .keep { observed["onRemove"] = handle.onRemove == .cascade ? "cascade" : "restrict" }
                // The hash of what `extend schema` blocks add to its state.
                if handle.extensionHash != 0 { observed["extensionHash"] = hex(handle.extensionHash) }
                // And the times of a lease type in microseconds.
                if handle.isLease { observed["lease"] = ["idle": handle.idleMicroseconds, "grace": handle.graceMicroseconds] }
                result["handle"] = observed
                if let state = input["contentHash"], state != .null { result["contentHash"] = try contentHash(handle, state) }
                if let base = input["changeBase"], base.objectValue != nil { result["changeBase"] = try changeBase(handle, base) }
                if let leases = input["leases"], leases.objectValue != nil { result["leases"] = try LeaseObservations.run(handle, leases) }
                if let ids = input["ids"], ids.objectValue != nil { result["ids"] = try self.ids(handle, ids) }
            }
            if let document = input["document"]?.stringValue { result["document"] = check(set, document, root, parameters) }
            if let read = input["readDocument"], read != .null { result["readDocument"] = try readDocument(set, read) }
            if let store = input["store"], store.objectValue != nil { result["store"] = try stores(set, store) }
            if input["bind"]?.boolValue == true, let root {
                let bound = try set.schema(root).bind(parameters: parameters)
                result["bindingHash"] = hex(bound.bindingHash)
                result["maxByteCount"] = bound.maxByteCount
                if let encode = input["encode"], encode != .null { result["encoded"] = try self.encode(bound, encode, input) }
                if let decode = input["decode"]?.stringValue { result["decoded"] = self.decode(bound, decode, input) }
                if let key = input["key"]?.stringValue { result["key"] = try GesSchemaValues.readKey(bound, bytes(key)) }
                if let message = input["complete"], message != .null { result["completed"] = try complete(bound, message) }
                if let delta = input["deltaEncode"], delta != .null { result["deltaEncoded"] = deltaEncode(bound, delta) }
                if let delta = input["deltaDecode"], delta != .null { result["deltaDecoded"] = deltaDecode(bound, delta) }
                if let dump = input["dump"]?.stringValue {
                    let read = input["dumpBaseline"]?.stringValue.map { GesSchemaDump.read(bound, data: bytes(dump), baseline: bytes($0)) } ?? GesSchemaDump.read(bound, data: bytes(dump))
                    result["dump"] = ["text": read.text, "valid": read.isValid]
                }
            }
        } catch let error as GesSchemaError {
            var reported: [String: Any] = ["code": error.code, "line": error.line, "column": error.column, "source": error.sourceName]
            if let other = error.other { reported["other"] = ["source": other.sourceName, "line": other.line ?? 0, "column": other.column ?? 0] }
            let errors = error.diagnostics.map(describe)
            let syntaxErrors = (input["sources"]?.arrayValue ?? []).reduce(0) { $0 + GesSchemaSourceReader.read($1.stringValue!).errors.count }
            return ["status": "ok", "schema": ["error": reported, "errors": errors, "syntaxErrors": syntaxErrors]]
        }
        return ["status": "ok", "schema": result]
    }

    private static func describe(_ diagnostic: GesDiagnostic) -> [String: Any] {
        let location = diagnostic.sourceLocation
        var entry: [String: Any] = ["code": diagnostic.code, "source": location?.sourceName ?? "", "line": location?.line ?? 0, "column": location?.column ?? 0]
        entry["endLine"] = location?.endLine ?? 0
        entry["endColumn"] = location?.endColumn ?? 0
        if let other = diagnostic.other { entry["other"] = ["source": other.sourceName, "line": other.line ?? 0, "column": other.column ?? 0] }
        return entry
    }

    // The modules of the set and that of each declaration with a public description, by the name it is written with.
    private static func modules(_ set: GesSchemaSet) -> [String: Any] {
        var declared: [String: String] = [:]
        for schema in set.schemas { declared[schema.kind == .schema ? ":" + schema.name : schema.name + "()"] = schema.module }
        for handle in set.handleTypes { declared["@" + handle.name] = handle.module }
        for network in set.networks { declared[":" + network.name] = network.module }
        for declaration in set.extensions { declared[":" + declaration.reference.signatureID] = declaration.module }
        for external in set.externalTypes { declared[":" + external.name] = external.module }
        for imports in set.importSets { declared["imports " + imports.name] = imports.module }
        return ["names": set.modules, "declarations": declared]
    }

    // A registry of the given signatures, which lists others where a case says so and none where it cannot list.
    private struct ScriptedRegistry: GesExtensionRegistry, GesExtensionFunction {
        let resolved: Set<String>
        let references: [GesExtensionReference]?

        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { resolved.contains(reference.signatureID) ? self : nil }

        func invoke(_ call: GesExtensionCall) throws {}
    }

    private static func checkExtensions(_ set: GesSchemaSet, _ check: Input) throws -> Any {
        var registry: (any GesExtensionRegistry)?
        if let resolves = check["resolves"], resolves != .null {
            registry = ScriptedRegistry(resolved: Set(try Validation.strings(resolves)), references: try check["lists"].flatMap { $0 == .null ? nil : try Validation.strings($0).map(reference) })
        }
        for library in try Validation.strings(check.required("behind")).reversed() { registry = library == "host" ? GesHostLibrary.extensions(next: registry) : GesGeometryLibrary.extensions(next: registry) }
        guard let registry else { throw ConformanceExecutionError.invalidInput("Only a library can stand without a registry.") }
        do {
            return try set.checkExtensions(registry, namespaces: Validation.strings(check.required("namespaces"))).map { ($0.kind == .missing ? "missing " : "undeclared ") + $0.reference.signatureID }
        } catch GesApiError.invalidArgument {
            return "invalidArgument"
        }
    }

    // A registry of the given definitions, which resolves none of some constructors and lists none of some types, or cannot list.
    private struct ScriptedTypes: GesExternalTypeRegistry {
        let definitions: [GesExternalTypeDefinition]
        let lists: Bool
        let unresolved: Set<String>
        let hidden: Set<String>

        var types: [GesExternalTypeDefinition]? { lists ? definitions.filter { !hidden.contains($0.name) } : nil }

        func resolve(_ reference: GesExternalTypeConstructorReference) -> (any GesExternalTypeConstructor)? {
            if unresolved.contains(reference.signatureID) { return nil }
            return definitions.lazy.flatMap(\.constructors).first { $0.signatureID == reference.signatureID }.map(ScriptedConstructor.init)
        }
    }

    private struct ScriptedConstructor: GesExternalTypeConstructor {
        let definition: GesExternalTypeConstructorDefinition

        func invoke(_ call: GesExternalTypeConstructorCall) throws {}
    }

    /// A definition whose types are written as a registry names them, a Quantity, Point or Vector with its unit such as `Point(m)`.
    static func definition(_ input: Input) throws -> GesExternalTypeDefinition {
        try Validation.fields(input, ["name", "fields", "constructors"])
        let name = try input.text("name")
        return try GesExternalTypeDefinition(
            name: name,
            fields: (input.required("fields").objectValue ?? []).map { field in
                let (type, kind, unit) = typed(field.value.stringValue ?? "")
                return try kind.map { try .init(name: field.key, kind: $0, unit: unit) } ?? .init(name: field.key, typeName: type)
            },
            constructors: Validation.array(input.required("constructors")).map { constructor in
                let parameters = (constructor.objectValue ?? []).map { ($0.key, typed($0.value.stringValue ?? "")) }
                return try .init(typeName: name, parameters: parameters.map { label, given in try given.1.map { try .init(name: label, kind: $0, unit: given.2) } ?? .init(name: label, typeName: given.0) })
            }
        )
    }

    private static func typed(_ type: String) -> (type: String, kind: GesBytecodeTypeKind?, unit: GesQuantityUnit) {
        guard let open = type.firstIndex(of: "(") else { return (type, nil, .none) }
        let kinds: [String: GesBytecodeTypeKind] = ["Quantity": .float, "Point": .point, "Vector": .vector]
        return ("", kinds[String(type[..<open])], GesQuantityUnit(quantityName: String(type[type.index(after: open)...].dropLast())) ?? .none)
    }

    private static func checkExternalTypes(_ set: GesSchemaSet, _ check: Input) throws -> Any {
        var registry: any GesExternalTypeRegistry = try ScriptedTypes(
            definitions: Validation.array(check.required("registry")).map(definition),
            lists: check["lists"]?.boolValue == true,
            unresolved: Set(Validation.strings(check.required("unresolved"))),
            hidden: Set(Validation.strings(check.required("hidden")))
        )
        if check["behind"]?.boolValue == true { registry = GesGeometryLibrary.externalTypes(next: registry) }
        do {
            return try set.checkExternalTypes(registry, types: Validation.strings(check.required("types"))).map { issue in
                let kind = issue.kind == .missing ? "missing " : issue.kind == .undeclared ? "undeclared " : "different "
                return kind + (issue.constructor?.signatureID ?? issue.typeName) + (issue.fieldName.isEmpty ? "" : "." + issue.fieldName)
            }
        } catch GesApiError.invalidArgument {
            return "invalidArgument"
        }
    }

    /// The reference of a signature such as `a.b.f(x,_)`.
    static func reference(_ signature: String) throws -> GesExtensionReference {
        guard signature.last == ")", let open = signature.firstIndex(of: "("), let dot = signature[..<open].lastIndex(of: ".") else { throw ConformanceExecutionError.invalidInput("Invalid extension signature.") }
        return try .init(
            extensionName: String(signature[..<dot]),
            functionName: String(signature[signature.index(after: dot)..<open]),
            argumentLabels: signature[signature.index(after: open)...].dropLast().split(separator: ",").map(String.init)
        )
    }

    // Only what differs from the default, so that expectations stay readable.
    private static func describe(_ schema: GesSchema) -> [String: Any] {
        var result: [String: Any] = ["name": schema.name]
        switch schema.kind {
        case .schema: result["kind"] = "Schema"
        case .message: result["kind"] = "Message"
        case .messages: result["kind"] = "Messages"
        }
        if let wire = schema.wireGroup { result["wireGroup"] = wire }
        if let model = schema.modelGroup { result["modelGroup"] = model }
        if !schema.parameters.isEmpty {
            result["parameters"] = schema.parameters.map { parameter -> [String: Any] in
                var entry: [String: Any] = ["name": parameter.name, "kind": parameter.kind.rawValue]
                if parameter.unit != .none { entry["unit"] = parameter.unit.rawValue }
                return entry
            }
        }
        if schema.isAbstract { result["abstract"] = true }
        if schema.isOpen { result["open"] = true }
        if schema.extensionHash != 0 { result["extensionHash"] = hex(schema.extensionHash) }
        if schema.packedWidth > 0 {
            result["packedWidth"] = schema.packedWidth
            result["packedBits"] = schema.packedBits
        }
        if !schema.takes.isEmpty {
            result["takes"] = schema.takes.map { take -> [String: Any] in
                var entry: [String: Any] = ["schema": take.schema.name]
                if take.isAllOptional { entry["allOptional"] = true }
                if !take.without.isEmpty { entry["without"] = take.without }
                return entry
            }
        }
        if !schema.fields.isEmpty { result["fields"] = schema.fields.map(describe) }
        if !schema.computedFields.isEmpty {
            result["computed"] = schema.computedFields.map { field -> [String: Any] in
                var entry: [String: Any] = ["name": field.name, "kind": field.kind.rawValue]
                if field.unit != .none { entry["unit"] = field.unit.rawValue }
                if field.isInteger { entry["integer"] = true }
                if field.isOptional { entry["optional"] = true }
                entry["expression"] = field.expression
                return entry
            }
        }
        if !schema.constants.isEmpty {
            result["constants"] = schema.constants.map { constant -> [String: Any] in
                var entry: [String: Any] = ["name": constant.name, "kind": constant.kind.rawValue]
                if constant.unit != .none { entry["unit"] = constant.unit.rawValue }
                if constant.isInteger { entry["integer"] = true }
                entry["value"] = text(constant.value)
                return entry
            }
        }
        if !schema.tags.isEmpty { result["tags"] = schema.tags }
        if !schema.members.isEmpty { result["members"] = schema.members.map(\.name) }
        return result
    }

    private static func describe(_ field: GesSchemaFieldInfo) -> [String: Any] {
        var entry: [String: Any] = ["name": field.name, "alternatives": field.alternatives.map(describe)]
        if field.isUnlabeled { entry["unlabeled"] = true }
        if field.isOptional { entry["optional"] = true }
        if field.isKey { entry["key"] = true }
        if field.block != .none { entry["block"] = field.block.rawValue }
        if let fallback = field.defaultValue { entry["default"] = describeDefault(fallback) }
        if let block = field.addedBy { entry["addedBy"] = ["source": block.sourceName, "line": block.line!, "column": block.column!] as [String: Any] }
        return entry
    }

    private static func describe(_ declared: GesExtensionDeclaration) -> [String: Any] {
        var result: [String: Any] = [
            "namespace": declared.namespace, "name": declared.name, "signature": declared.reference.signatureID, "result": declared.result.map(describe),
        ]
        if declared.isPredicate { result["predicate"] = true }
        if declared.isResultOptional { result["optional"] = true }
        if !declared.arguments.isEmpty { result["arguments"] = declared.arguments.map(describe) }
        return result
    }

    private static func describe(_ external: GesExternalDeclaration) -> [String: Any] {
        var result: [String: Any] = ["name": external.name]
        if !external.fields.isEmpty { result["fields"] = external.fields.map(describe) }
        if !external.constructors.isEmpty {
            result["constructors"] = external.constructors.map { ["signature": $0.reference.signatureID, "arguments": $0.arguments.map(describe)] as [String: Any] }
        }
        return result
    }

    private static func describeDefault(_ fallback: GesSchemaDefaultInfo) -> [String: Any] {
        let kinds: [GesSchemaDefaultKind: String] = [.number: "Number", .boolean: "Boolean", .tag: "Tag", .field: "Field", .record: "Record", .empty: "Empty", .text: "Text"]
        var described: [String: Any] = ["kind": kinds[fallback.kind]!]
        if let number = fallback.number {
            described["value"] = text(number)
        } else if fallback.kind == .boolean {
            described["value"] = fallback.boolean
        } else if fallback.kind == .text {
            described["value"] = fallback.name
        } else if fallback.kind == .record {
            described["entries"] = fallback.entries.map { ["name": $0.name, "value": describeDefault($0.value)] as [String: Any] }
        } else if fallback.kind != .empty {
            described["name"] = fallback.name
        }
        return described
    }

    private static func describe(_ type: GesSchemaType) -> [String: Any] {
        var result: [String: Any] = ["kind": type.kind.rawValue]
        if type.unit != .none { result["unit"] = type.unit.rawValue }
        limits(&result, type.isInteger, type.isWrapping, type.lower, type.upper, type.step, type.delta)
        if !type.tags.isEmpty { result["tags"] = type.tags }
        if let max = type.max { result["max"] = max }
        if !type.element.isEmpty { result["element"] = type.element.map(describe) }
        if type.depth > 0 { result["depth"] = type.depth }
        if !type.axes.isEmpty {
            result["axes"] = type.axes.map { axis -> [String: Any] in
                var entry: [String: Any] = ["name": axis.name]
                limits(&entry, axis.isInteger, axis.isWrapping, axis.lower, axis.upper, axis.step, axis.delta)
                return entry
            }
        }
        if type.hasFreeUnit { result["freeUnit"] = true }
        if !type.externalType.isEmpty { result["external"] = type.externalType }
        if let schema = type.schema { result["schema"] = schema.name }
        if type.kind == .type, let handle = type.handleType { result["handleType"] = handle.name }
        if let within = type.within { result["within"] = within.name }
        if type.bound != .any { result["bound"] = type.bound.rawValue }
        if !type.boundType.isEmpty { result["boundType"] = type.boundType }
        if type.anchorKind != .none {
            result["anchorKind"] = type.anchorKind.rawValue
            result["anchor"] = type.anchor
            if !type.anchorList.isEmpty { result["anchorList"] = type.anchorList }
        }
        if !type.roots.isEmpty { result["roots"] = type.roots }
        if type.isRelative { result["relative"] = true }
        if !type.relativeTo.isEmpty { result["relativeTo"] = type.relativeTo }
        return result
    }

    private static func limits(_ result: inout [String: Any], _ integer: Bool, _ wrapping: Bool, _ lower: GesSchemaBound?, _ upper: GesSchemaBound?, _ step: GesSchemaBound?, _ delta: GesSchemaBound?) {
        if integer { result["integer"] = true }
        if wrapping { result["wrapping"] = true }
        if let lower { result["lower"] = text(lower) }
        if let upper { result["upper"] = text(upper) }
        if let step { result["step"] = text(step) }
        if let delta { result["delta"] = text(delta) }
    }

    private static func text(_ bound: GesSchemaBound) -> String { bound.isParameter ? "parameter \(bound.parameter)" : "\(bound.significand)e\(bound.exponent)" }

    // Reads a document as generated models do: the header names an expected schema, and the entries are checked against it.
    // A printed document also reports its text, printed as a generated model prints it, and what reading that text gives.
    private static func readDocument(_ set: GesSchemaSet, _ input: Input) throws -> [String: Any] {
        try Validation.fields(input, ["text", "expected", "print"])
        let expected = try input.values("expected").map { $0.stringValue ?? "" }
        let print = input["print"].flatMap { $0 == .null ? nil : $0 }
        return try readDocument(set, try input.text("text"), expected, print: try print.map { try DocumentApiObservations.format($0) })
    }

    private static func readDocument(_ set: GesSchemaSet, _ text: String, _ expected: [String], print: GesDocumentFormat? = nil) throws -> [String: Any] {
        do {
            let document = try GesSchemaDocument(text, schemas: set, expected: expected)
            var result: [String: Any] = ["schema": document.schema, "value": try RuntimeValues.encode(document.value)]
            if let print {
                let printed = try GesSchemaDocument.text(document.value, schemas: set, format: print)
                result["printed"] = printed
                result["reread"] = try readDocument(set, printed, expected)
            }
            return result
        } catch let error as GesDocumentError {
            return ["error": ["code": error.code, "line": error.line, "column": error.column, "path": error.path]]
        }
    }

    // Reads the stores in order, each with every earlier one as a dependency, from named roots or from sources: the entries
    // of every type the last read names, with the sources of its last type, the errors of the first that fails, or the code
    // of a source failure. A printed input adds the document of the last read, or of the stores created from entries.
    private static func stores(_ set: GesSchemaSet, _ input: Input) throws -> [String: Any] {
        try Validation.fields(input, ["files", "stores", "latest", "index", "print", "create", "format", "state", "limits"])
        let format = try input["format"].flatMap { $0 == .null ? nil : try DocumentApiObservations.format($0) } ?? GesDocumentFormat()
        let read: [[GesStore]]
        do {
            read = try readGroups(set, input)
        } catch let error as GesStoreError {
            return ["errors": error.diagnostics.map(storeError)]
        } catch let error as GesHandleError {
            return ["failure": error.code]
        }
        // A state document read alone against every store read.
        if let state = input["state"], state != .null {
            do {
                let value = try GesStore.readState(try set.handleType(try state.text("type")), text: try state.text("text"), stores: read.flatMap { $0 }, limits: try documentLimits(input["limits"]) ?? .default)
                return ["state": try RuntimeValues.encode(value)]
            } catch let error as GesStoreError {
                return ["errors": error.diagnostics.map(storeError)]
            }
        }
        let last = read.last?.last
        var result: [String: Any] = [
            "entries": try (read.last ?? []).flatMap(\.entries).map { entry -> [String: Any] in
                ["id": entry.id, "handle": entry.handle.description, "origin": location(entry.origin), "value": try RuntimeValues.encode(entry.value)]
            },
            "sources": (last?.sources ?? []).map(\.description),
            "indexes": try last.map { try indexes($0, input) } ?? [:],
        ]
        if input["print"]?.boolValue == true { result["printed"] = try GesStore.text(read.last ?? [], format: format) }
        if let create = input["create"]?.arrayValue {
            do {
                let created = try create.map { store in
                    try GesStore(
                        try set.handleType(try store.text("type")),
                        entries: try store.values("entries").map { (try GesHandle(parsing: try $0.text("handle")), try RuntimeValues.decode(try $0.required("state"))) }
                    )
                }
                result["printed"] = try GesStore.text(created, format: format)
            } catch GesApiError.invalidArgument {
                result["printFailure"] = "invalidArgument"
            }
        }
        return result
    }

    // Reads the stores of a store input in order, each with every earlier one as a dependency; the first failure throws.
    static func readStores(_ set: GesSchemaSet, _ input: Input) throws -> [GesStore] { try readGroups(set, input).flatMap { $0 } }

    // The limits of store documents, or nil where the request leaves them out; an absent member is that of every document.
    static func documentLimits(_ input: Input?) throws -> GesDocumentLimits? {
        guard let input, input != .null else { return nil }
        try Validation.fields(input, ["scalars", "items"])
        let limits = [try input.required("scalars"), try input.required("items")]
        try Validation.require(limits.allSatisfy { $0 == .null || $0.integerValue != nil })
        return GesDocumentLimits(maxInputScalars: limits[0].integerValue, maxItems: limits[1].integerValue)
    }

    // Reads the stores of a store input in order, each read with one or several types; the first failure throws.
    private static func readGroups(_ set: GesSchemaSet, _ input: Input) throws -> [[GesStore]] {
        let table = try input.values("files").map { file in
            StoreFile(root: try file.text("root"), path: try file.text("path"), text: try file.text("text"), version: try optionalInt64(file["version"]))
        }
        let limits = try documentLimits(input["limits"]) ?? .default
        let files = StoreFiles(files: table)
        let source = StoreSource(files: table, latest: try optionalInt64(input["latest"]))
        var read: [[GesStore]] = []
        var known: [GesStore] = []
        for store in input.values("stores") {
            let types = try store.values("types").map { try set.handleType($0.stringValue ?? "") }
            let group: [GesStore]
            if let sources = store["sources"]?.arrayValue {
                let roots = try sources.map { GesStoreSourceRoot(handle: try GesHandle(parsing: try $0.text("handle")), path: try $0.text("path")) }
                group = try GesStore.read(types, roots: roots, source: source, dependencies: known, limits: limits)
            } else {
                let roots = try store.values("roots").map { GesStoreRoot(name: try $0.text("name"), path: try $0.text("path")) }
                group = try GesStore.read(types, roots: roots, files: files, dependencies: known, limits: limits)
            }
            read.append(group)
            known.append(contentsOf: group)
        }
        return read
    }

    // The handles of the last store through each requested projection, by projection name.
    private static func indexes(_ store: GesStore, _ input: Input) throws -> [String: Any] {
        var result: [String: Any] = [:]
        for name in input["index"]?.arrayValue ?? [] {
            let text = name.stringValue ?? ""
            guard let projection = store.type.projections.first(where: { $0.name == text }) else {
                throw ConformanceExecutionError.invalidInput("':\(text)' is no projection of '@\(store.type.name)'.")
            }
            result[projection.name] = try store.index(projection).map(\.description)
        }
        return result
    }

    private static func optionalInt64(_ input: Input?) throws -> Int64? {
        guard let input, input != .null else { return nil }
        guard let text = input.numberValue, let value = Int64(text) else { throw ConformanceExecutionError.invalidInput("Expected an integer") }
        return value
    }

    private static func storeError(_ diagnostic: GesStoreDiagnostic) -> [String: Any] {
        var error: [String: Any] = ["code": diagnostic.code, "location": location(diagnostic.location)]
        if !diagnostic.fieldPath.isEmpty { error["fieldPath"] = diagnostic.fieldPath }
        if let other = diagnostic.other { error["other"] = location(other) }
        if let suggestion = diagnostic.suggestion { error["suggestion"] = suggestion }
        return error
    }

    private static func location(_ location: GesSourceLocation) -> [String: Any] {
        var result: [String: Any] = ["root": location.moduleName, "path": location.sourceName]
        if let line = location.line { result["line"] = line }
        if let column = location.column { result["column"] = column }
        return result
    }

    private struct StoreFile {
        let root: String
        let path: String
        let text: String
        let version: Int64?
    }

    private struct StoreFiles: GesStoreFiles {
        let files: [StoreFile]

        func read(root: String, path: String) -> String? { Self.find(files, root, path)?.text }

        static func find(_ files: [StoreFile], _ root: String, _ path: String) -> StoreFile? {
            files.first { $0.root.utf8.elementsEqual(root.utf8) && $0.path.utf8.elementsEqual(path.utf8) }
        }
    }

    // Answers a root file from the table: its root is the root handle's id. A present file answers with its own version,
    // else the root handle's, else the latest.
    private struct StoreSource: GesStoreSource {
        let files: [StoreFile]
        let latest: Int64?

        func read(root: GesHandle, path: String) -> GesStoreFile {
            let name = root.id.valueKind == .text ? root.id.asText : String(root.id.asInteger)
            guard let file = StoreFiles.find(files, name, path) else { return .missing }
            if let own = file.version { return GesStoreFile(text: file.text, version: .integer(own)) }
            if root.hasVersion { return GesStoreFile(text: file.text, version: root.version) }
            return GesStoreFile(text: file.text, version: latest.map { .integer($0) } ?? .nothing)
        }
    }

    private static func check(_ set: GesSchemaSet, _ document: String, _ root: String?, _ parameters: GesSchemaParameters) -> [String: Any] {
        do {
            if let root {
                try set.schema(root).checkDocument(document, parameters: parameters)
            } else {
                try set.checkDocument(document, parameters: parameters)
            }
            return ["ok": true]
        } catch let error as GesSchemaError {
            let validation = root.flatMap { try? set.schema($0).validateDocument(document, parameters: parameters) } ?? set.validateDocument(document, parameters: parameters)
            return ["error": ["code": error.code, "line": error.line, "column": error.column], "errors": DocumentApiObservations.errors(validation)]
        } catch {
            return ["error": ["code": "\(error)", "line": 0, "column": 0]]
        }
    }

    // A base in its text form: absent, bytes: and the hex digits, hash: and 16 hex digits, none, or invalidArgument.
    private static func changeBase(_ handle: GesHandleType, _ input: Input) throws -> String {
        do {
            let state = try RuntimeValues.decode(try input.required("state"))
            guard let base = try GesChangeBase(of: handle, state: state, path: input["path"]?.stringValue) else { return "none" }
            switch base.kind {
            case .absent: return "absent"
            case .bytes: return "bytes:" + hexadecimal(base.bytes)
            case .hash: return "hash:" + hex(base.hash)
            }
        } catch is GesApiError {
            return "invalidArgument"
        }
    }

    // The id each value gives a handle, and the value each text stands for as an id; null for one the type refuses.
    private static func ids(_ type: GesHandleType, _ input: Input) throws -> [String: Any] {
        func refused(_ read: () throws -> Any) throws -> Any {
            do { return try read() } catch GesApiError.invalidArgument { return NSNull() }
        }

        let root = type.root ?? type
        let values = try input.values("values").map { raw -> Any in
            let value = try RuntimeValues.decode(raw)
            return try refused {
                let id = try type.handle(value).id
                return id.integerValue as Any? ?? id.asText
            }
        }
        let texts = try input.values("texts").map { raw -> Any in
            return try refused {
                let handle = try GesHandle(typeName: root.name, id: .text(raw.stringValue ?? ""))
                return try RuntimeValues.encode(type.idValue(type.isKeyed ? GesHandle(typeName: type.name, keyedBy: handle) : GesHandle(typeName: type.name, id: handle.id)))
            }
        }
        return ["values": values, "texts": texts]
    }

    private static func contentHash(_ handle: GesHandleType, _ state: Input) throws -> Any {
        do {
            return try GesSchemaValues.contentHash(handle, state: RuntimeValues.decode(state)).description
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        }
    }

    private static func encode(_ bound: GesBoundSchema, _ value: Input, _ input: Input) throws -> [String: Any] {
        do {
            let size = integer(input["encodeBuffer"])
            var subject = try RuntimeValues.decode(value)
            let externalFields = input.values("externalFields").compactMap(\.stringValue)
            if !externalFields.isEmpty {
                let fields: [(key: String, value: GesValue)] = try subject.asMap!.map { entry in
                    (key: entry.key, value: externalFields.contains(entry.key) ? .external(try ApiObservations.ExternalRecord(entry.value)) : entry.value)
                }
                subject = .record(typeName: subject.customTypeName!, fields)
            }
            if input["encodeExternal"]?.boolValue == true { subject = .external(try ApiObservations.ExternalRecord(subject, failingField: input["failingField"]?.stringValue, failingCode: input["failingCode"]?.stringValue)) }
            if let baseline = input["baseline"], baseline != .null {
                return ["bytes": hexadecimal(try GesSchemaValues.encode(bound, subject, baseline: try self.baseline(baseline, input)))]
            }
            return ["bytes": hexadecimal(try GesSchemaValues.encode(bound, subject, bufferSize: size))]
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        } catch let error as any GesFatalRuntimeError {
            return ["failure": error.diagnostic.code]
        }
    }

    private static func baseline(_ baseline: Input, _ input: Input) throws -> GesValue {
        let value = try RuntimeValues.decode(baseline)
        return input["baselineExternal"]?.boolValue == true ? .external(try ApiObservations.ExternalRecord(value, failingField: input["baselineFailingField"]?.stringValue, failingCode: input["failingCode"]?.stringValue)) : value
    }

    private static func deltaEncode(_ bound: GesBoundSchema, _ input: Input) -> [String: Any] {
        let record = bytes(input["record"]!.stringValue!)
        let baseline = bytes(input["baseline"]!.stringValue!)
        var buffer = [UInt8](repeating: 0, count: bound.maxByteCount)
        do {
            let length = try buffer.withUnsafeMutableBytes { target in
                try record.withUnsafeBytes { first in
                    try baseline.withUnsafeBytes { second in
                        try GesSchemaDelta.encode(bound, record: first, baseline: second, into: target)
                    }
                }
            }
            return ["bytes": hexadecimal(Array(buffer[0..<length]))]
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        } catch {
            return ["error": ["code": "\(error)", "path": ""]]
        }
    }

    private static func deltaDecode(_ bound: GesBoundSchema, _ input: Input) -> [String: Any] {
        let delta = bytes(input["delta"]!.stringValue!)
        let baseline = bytes(input["baseline"]!.stringValue!)
        var buffer = [UInt8](repeating: 0, count: bound.maxByteCount)
        do {
            let decoded = try buffer.withUnsafeMutableBytes { target in
                try delta.withUnsafeBytes { first in
                    try baseline.withUnsafeBytes { second in
                        try GesSchemaDelta.decode(bound, delta: first, baseline: second, into: target)
                    }
                }
            }
            return ["record": hexadecimal(Array(buffer[0..<decoded.byteCount])), "deltaByteCount": decoded.deltaByteCount]
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        } catch {
            return ["error": ["code": "\(error)", "path": ""]]
        }
    }

    // The issues of a message as it was sent, without their details, whose wording is no portable result.
    private static func checkMessage(_ schema: GesSchema, _ input: Input, _ parameters: GesSchemaParameters) throws -> [[String: String]] {
        guard let message = try RuntimeValues.decode(input).messageValue else { throw ConformanceExecutionError.invalidInput("checkMessages requires messages") }
        return try GesSchemaValues.checkMessage(schema, message, parameters: parameters).map { ["code": $0.code, "place": $0.place, "path": $0.path] }
    }

    // The lenient read of a message, then the strict encoding of the completed message.
    private static func complete(_ bound: GesBoundSchema, _ input: Input) throws -> [String: Any] {
        guard let message = try RuntimeValues.decode(input).messageValue else { throw ConformanceExecutionError.invalidInput("complete requires a message") }
        do {
            let completed = try GesSchemaValues.completeMessage(bound, message)
            return ["value": try RuntimeValues.encode(.message(completed)), "bytes": hexadecimal(try GesSchemaValues.encode(bound, .message(completed)))]
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        }
    }

    private static func decode(_ bound: GesBoundSchema, _ hex: String, _ input: Input) -> [String: Any] {
        do {
            let limit = integer(input["decodeLimit"]) ?? .max
            let decoded: GesSchemaDecoded
            if let baseline = input["baseline"], baseline != .null {
                decoded = try GesSchemaValues.decode(bound, bytes(hex), baseline: try self.baseline(baseline, input), byteLimit: limit)
            } else {
                decoded = try GesSchemaValues.decode(bound, bytes(hex), byteLimit: limit)
            }
            return ["value": try RuntimeValues.encode(decoded.value), "byteCount": decoded.byteCount]
        } catch let error as GesWireError {
            return ["error": ["code": error.code, "path": error.path]]
        } catch let error as any GesFatalRuntimeError {
            return ["failure": error.diagnostic.code]
        } catch {
            return ["error": ["code": "\(error)", "path": ""]]
        }
    }

    private static func integer(_ input: Input?) -> Int? {
        if case .number(let text)? = input { return Int(text) }
        return nil
    }

    private static func hex(_ value: UInt64) -> String {
        let digits = String(value, radix: 16)
        return String(repeating: "0", count: 16 - digits.count) + digits
    }

    private static func hexadecimal(_ bytes: [UInt8]) -> String {
        bytes.map { $0 < 16 ? "0" + String($0, radix: 16) : String($0, radix: 16) }.joined()
    }

    private static func bytes(_ hex: String) -> [UInt8] {
        let digits = Array(hex.utf8)
        return stride(from: 0, to: digits.count, by: 2).map { UInt8(String(decoding: digits[$0..<($0 + 2)], as: UTF8.self), radix: 16) ?? 0 }
    }
}
