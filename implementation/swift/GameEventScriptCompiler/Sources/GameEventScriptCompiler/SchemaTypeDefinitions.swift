// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime

// The schema types a program knows through its declared handle types and its imports (specs/Schemas.md#schema-types-in-scripts), as
// records of their fields with their script types, without rules or a constructor, as GesSchemaTypeDefinitions of the C#
// compiler. Runtime's `GesHandleType.schemaTypes` walks the resolved schema model, which is internal to Runtime.
enum GesSchemaTypeDefinitions {
    // The schema types by name, and the names two schema sets declare with different fields, with the handle types or
    // imported schemas that reached each declaration, in name order.
    static func build(_ handleTypes: [String: GesHandleType], _ imported: [GesSchema]) -> (types: [String: GesRecord], conflicts: [(name: String, first: String, second: String)]) {
        let (known, conflicts) = GesHandleType.schemaTypes(handleTypes, imported: imported)
        let location = GesSourceLocation(sourceName: "UnknownSource")
        var types: [String: GesRecord] = [:]
        for (name, fields) in known {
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
            types[name] = GesRecord(name: name, fields: fields, location: location)
        }
        return (types, conflicts)
    }
}
