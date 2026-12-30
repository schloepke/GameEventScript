// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime

// The schema types a program knows through its imports (specs/Schemas.md#schema-types-in-scripts), as records of their fields with their
// script types, without rules or a constructor, as GesSchemaTypeDefinitions of the C# compiler. Runtime's `GesHandleType.scriptFields`
// reads the resolved schema model, which is internal to Runtime.
enum GesSchemaTypeDefinitions {
    // The schema types by name, which are unique in the one schema set of a compilation.
    static func build(_ handleTypes: [String: GesHandleType], _ imported: [GesSchema]) -> [String: GesRecord] {
        let location = GesSourceLocation(sourceName: "UnknownSource")
        var types: [String: GesRecord] = [:]
        for schema in imported {
            let fields = GesHandleType.scriptFields(of: schema, handleTypes).map {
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
            types[schema.name] = GesRecord(name: schema.name, fields: fields, location: location)
        }
        return types
    }
}
