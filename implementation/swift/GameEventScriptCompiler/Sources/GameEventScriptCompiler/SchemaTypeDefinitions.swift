// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime

// The types of schemas a program knows through its imports (specs/Schemas.md#schema-types-in-scripts), as records of their fields with their
// script types, without rules or a constructor, as GesSchemaTypeDefinitions of the C# compiler. Runtime's `GesHandleType.scriptFields`
// reads the resolved schema model, which is internal to Runtime.
enum GesSchemaTypeDefinitions {
    // An external type of the catalog or of an import: its fields, and the labels each constructor takes.
    struct ExternalType {
        let record: GesRecord
        let constructors: [[String]]
    }

    private static let location = GesSourceLocation(sourceName: "UnknownSource")

    // The schema types by name, which are unique in the one schema set of a compilation.
    static func build(_ handleTypes: [String: GesHandleType], _ imported: [GesSchema]) -> [String: GesRecord] {
        var types: [String: GesRecord] = [:]
        for schema in imported {
            types[schema.name] = record(schema.name, GesHandleType.scriptFields(of: schema, handleTypes))
        }
        return types
    }

    // An external type a set declares, for the validator: its fields as those of a schema type, and the labels its constructors take.
    static func build(_ external: GesExternalDeclaration, of set: GesSchemaSet, _ handleTypes: [String: GesHandleType]) -> ExternalType {
        .init(record: record(external.name, set.scriptFields(of: external, handleTypes)), constructors: external.constructors.map { $0.arguments.map(\.name) })
    }

    // The same for one of the catalog, whose field types the validator does not know.
    static func build(_ definition: GesExternalTypeDefinition) -> ExternalType {
        let fields: [ScriptField] = definition.fields.map { ($0.name, "", nil, 0, false) }
        return .init(record: record(definition.name, fields), constructors: definition.constructors.map { $0.parameters.map(\.name) })
    }

    private typealias ScriptField = (name: String, type: String, element: String?, bound: Int64, exact: Bool)

    private static func record(_ name: String, _ fields: [ScriptField]) -> GesRecord {
        let fields = fields.map {
            GesField(
                name: $0.name,
                type: $0.type.isEmpty ? "unknown" : $0.type,
                label: nil,
                minimum: nil,
                maximum: nil,
                computed: nil,
                fallback: nil,
                elementType: $0.element,
                listBound: $0.bound,
                listExact: $0.exact,
                location: location
            )
        }
        return GesRecord(name: name, fields: fields, location: location)
    }
}
