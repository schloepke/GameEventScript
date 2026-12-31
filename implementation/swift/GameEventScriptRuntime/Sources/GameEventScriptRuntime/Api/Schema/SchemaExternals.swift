// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

private typealias Code = GesSchemaDiagnostic

/// A type of the application that an `external` block of a schema source declares: the fields a script reads and the constructors
/// it calls. A declaration describes; it has no encoding, a compiler imports it, and no Program, Host or registry reads it
/// (specs/Schemas.md#external-types).
public final class GesExternalDeclaration: Sendable {
    /// The module of the source that declares it; empty when that source names none (specs/Schemas.md#schema-modules).
    public let module: String
    /// The type name without the leading `:`.
    public let name: String
    /// The fields in source order. A default, key or block marker never stands on one.
    public let fields: [GesSchemaFieldInfo]
    /// The constructors in source order; empty when only the application makes values of the type.
    public let constructors: [GesExternalConstructorDeclaration]

    init(_ external: GesResolvedExternal) throws {
        module = external.scope.module
        name = external.syntax.name
        fields = external.fields.map { GesSchemaFieldInfo($0, []) }
        constructors = try external.constructors.map { try GesExternalConstructorDeclaration(external.syntax.name, $0) }
    }
}

/// One `constructor (...)` of an `external` block.
public final class GesExternalConstructorDeclaration: Sendable {
    /// The arguments in source order, each with the types it names itself or else those of its field. A call writes every label, in
    /// any order.
    public let arguments: [GesSchemaFieldInfo]
    /// The identity a call and a registry use: the type name and the set of labels.
    public let reference: GesExternalTypeConstructorReference

    init(_ typeName: String, _ arguments: [GesResolvedField]) throws {
        self.arguments = arguments.map { GesSchemaFieldInfo($0, []) }
        reference = try GesExternalTypeConstructorReference(typeName: typeName, argumentLabels: arguments.map(\.name))
    }
}

/// How the external types a registry offers differ from the declared ones.
public enum GesExternalTypeIssueKind: Sendable {
    /// A schema declares the type, field or constructor, but the registry does not have it.
    case missing
    /// The registry lists the type, field or constructor, but no checked declaration has it.
    case undeclared
    /// The registry gives a field or argument a type that fits no type of its declaration.
    case different
}

/// One difference that ``GesSchemaSet/checkExternalTypes(_:types:)`` found between declared external types and a registry.
public struct GesExternalTypeIssue: Sendable {
    /// What is wrong.
    public let kind: GesExternalTypeIssueKind
    /// The name of the external type, without the leading `:`.
    public let typeName: String
    /// The field, or with a ``constructor`` its argument; empty when the issue is the whole type or constructor.
    public let fieldName: String
    /// The constructor, or nil when the issue is the type or one of its fields.
    public let constructor: GesExternalTypeConstructorReference?

    init(_ kind: GesExternalTypeIssueKind, _ typeName: String, _ fieldName: String = "", _ constructor: GesExternalTypeConstructorReference? = nil) {
        self.kind = kind
        self.typeName = typeName
        self.fieldName = fieldName
        self.constructor = constructor
    }
}

extension GesSchemaSet {
    /// The external type of this name without `:`, or nil.
    @_spi(Compiler) public func findExternal(_ name: String) -> GesExternalDeclaration? { externals.byName[name]?.declaration }

    /// An external type of this set with every external type and schema that its fields and constructors reach, each once. A schema
    /// reaches no external type.
    @_spi(Compiler) public func reachedTypes(from external: GesExternalDeclaration) -> (externals: [GesExternalDeclaration], schemas: [GesSchema]) {
        var result: [GesExternalDeclaration] = []
        var schemas: [GesResolvedDeclaration] = []
        var visited: Set<String> = []
        var pending = [external.name]

        func reach(_ type: GesResolvedType) {
            if type.kind == .external { pending.append(type.referenceName) }
            if type.kind == .reference || type.kind == .failure, let reference = type.reference { schemas.append(reference) }
            for alternative in type.element ?? [] { reach(alternative) }
        }

        while let name = pending.popLast() {
            guard visited.insert(name).inserted, let resolved = externals.byName[name], let declaration = resolved.declaration else { continue }
            result.append(declaration)
            for field in resolved.fields + resolved.constructors.joined() { field.alternatives.forEach(reach) }
        }
        return (result, GesSchema.reached(from: schemas))
    }

    /// The fields of an external type of this set as `GesHandleType.scriptFields(of:_:)` gives those of a schema.
    @_spi(Compiler) public func scriptFields(
        of external: GesExternalDeclaration,
        _ types: [String: GesHandleType]
    ) -> [(name: String, type: String, element: String?, bound: Int64, exact: Bool)] {
        externals.byName[external.name].map { GesHandleType.scriptFields($0.fields, types) } ?? []
    }

    /// Compares the declared ``externalTypes`` with what a registry offers: the types, their fields and constructors and the kind and
    /// unit of each field and argument (specs/PublicApi.md#registry-check). Meant for a test of the embedding; no host calls it.
    ///
    /// - Parameters:
    ///   - registry: The registry as the host gets it. One that lists no ``GesExternalTypeRegistry/types`` is checked for declared
    ///     constructors only.
    ///   - types: The types the registry is to implement, each with or without the leading `:`; none means all that the set
    ///     declares. Whatever else the registry lists is undeclared.
    /// - Returns: What is missing or different in source order, then what is undeclared by its name; empty when both sides agree.
    /// - Throws: `GesApiError.invalidArgument` when the set declares no external type of one of the names, or an error of the registry.
    public func checkExternalTypes(_ registry: any GesExternalTypeRegistry, types: [String] = []) throws -> [GesExternalTypeIssue] {
        var selected: Set<String> = []
        for name in types {
            let plain = name.hasPrefix(":") ? String(name.dropFirst()) : name
            if !externalTypes.contains(where: { $0.name.unicodeScalars.elementsEqual(plain.unicodeScalars) }) {
                throw GesApiError.invalidArgument("The schemas declare no external type '\(name)'.")
            }
            selected.insert(plain)
        }

        let listed = registry.types
        var definitions: [String: GesExternalTypeDefinition] = [:]
        for definition in listed ?? [] where definitions[definition.name] == nil { definitions[definition.name] = definition }
        var issues: [GesExternalTypeIssue] = []
        var undeclared: [String: GesExternalTypeIssue] = [:]
        for type in externalTypes where selected.isEmpty || selected.contains(type.name) {
            try Self.checkExternalType(type, definitions.removeValue(forKey: type.name), listed != nil, registry, &issues, &undeclared)
        }
        for name in definitions.keys { undeclared[name] = GesExternalTypeIssue(.undeclared, name) }
        return issues + undeclared.sorted { GesText.scalarLess($0.key, $1.key) }.map(\.value)
    }

    private static func checkExternalType(
        _ type: GesExternalDeclaration,
        _ definition: GesExternalTypeDefinition?,
        _ lists: Bool,
        _ registry: any GesExternalTypeRegistry,
        _ issues: inout [GesExternalTypeIssue],
        _ undeclared: inout [String: GesExternalTypeIssue]
    ) throws {
        let constructors = try type.constructors.map { try registry.resolve($0.reference) }

        // A registry may resolve what it does not list, as the libraries of GES do; without either it does not know the type.
        if definition == nil && lists && constructors.allSatisfy({ $0 == nil }) {
            issues.append(GesExternalTypeIssue(.missing, type.name))
            return
        }

        if let definition {
            for field in type.fields {
                guard let given = definition.fields.first(where: { $0.name == field.name }) else {
                    issues.append(GesExternalTypeIssue(.missing, type.name, field.name))
                    continue
                }
                if !fits(field, given.typeName, given.kind, given.unit) { issues.append(GesExternalTypeIssue(.different, type.name, field.name)) }
            }
            for given in definition.fields where !type.fields.contains(where: { $0.name == given.name }) {
                undeclared[type.name + "." + given.name] = GesExternalTypeIssue(.undeclared, type.name, given.name)
            }
        }

        for (constructor, found) in zip(type.constructors, constructors) {
            guard let parameters = found?.definition.parameters else {
                issues.append(GesExternalTypeIssue(.missing, type.name, "", constructor.reference))
                continue
            }
            for argument in constructor.arguments {
                for parameter in parameters where parameter.name == argument.name && !fits(argument, parameter.typeName, parameter.kind, parameter.unit) {
                    issues.append(GesExternalTypeIssue(.different, type.name, argument.name, constructor.reference))
                }
            }
        }

        for given in definition?.constructors ?? [] where !type.constructors.contains(where: { $0.reference.signatureID == given.signatureID }) {
            let reference = try GesExternalTypeConstructorReference(typeName: type.name, argumentLabels: given.parameters.map(\.name))
            undeclared[given.signatureID] = GesExternalTypeIssue(.undeclared, type.name, "", reference)
        }
    }

    // Whether the one type a registry gives a field or argument is one of its declared types. `optional` stays uncompared, since a
    // definition cannot say it.
    private static func fits(_ declared: GesSchemaFieldInfo, _ typeName: String, _ kind: GesBytecodeTypeKind?, _ unit: GesQuantityUnit) -> Bool {
        declared.alternatives.contains { fits($0, typeName, kind, unit) }
    }

    // A registry's type without a unit keeps the unit of a value, so it fits every unit; one it only knows by name has the name of
    // the declaration. Flags are a Map for a script.
    private static func fits(_ declared: GesSchemaType, _ typeName: String, _ kind: GesBytecodeTypeKind?, _ unit: GesQuantityUnit) -> Bool {
        guard let kind else {
            let name = declared.kind == .external ? declared.externalType : declared.kind == .reference ? declared.schema!.name : declared.kind.rawValue
            return typeName == name || typeName == declared.named || typeName == declared.union || typeName == declared.tagSet
        }
        let fitsUnit = unit == .none || (!declared.hasFreeUnit && unit == declared.unit)
        return switch declared.kind {
        case .number: kind == .float && unit == .none
        case .quantity: kind == .float && fitsUnit
        case .point: kind == .point && fitsUnit
        case .vector: kind == .vector && fitsUnit
        case .flags: kind == .map
        default: GesExternalTypeNames.kind(declared.kind.rawValue) == kind
        }
    }
}

final class GesResolvedExternal {
    let syntax: GesSchemaDeclarationSyntax
    let scope: GesFileScope
    var fields: [GesResolvedField] = []
    // The arguments of each constructor.
    var constructors: [[GesResolvedField]] = []
    // The public object, once the set is read.
    var declaration: GesExternalDeclaration?

    init(_ syntax: GesSchemaDeclarationSyntax, _ scope: GesFileScope) {
        self.syntax = syntax
        self.scope = scope
    }
}

// The external types of a set, in source order and by name.
final class GesExternalNames {
    var ordered: [GesResolvedExternal] = []
    var byName: [String: GesResolvedExternal] = [:]
}

extension GesFileScope {
    func declareExternal(_ declaration: GesSchemaDeclarationSyntax, _ taken: Bool) throws {
        if GesSchemaTypeNames.isBuiltIn(declaration.name) && !(isBuiltin && ["Box", "Poly", "Disc"].contains(declaration.name)) {
            throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is a built-in type.")
        }
        if taken || externals.byName[declaration.name] != nil { throw error(Code.duplicateName, declaration.offset, "'\(declaration.name)' is declared twice.") }
        let external = GesResolvedExternal(declaration, self)
        externals.byName[declaration.name] = external
        externals.ordered.append(external)
        ownExternals.append(external)
    }

    // Refuses the name of an external type wherever a type needs an encoding (specs/Schemas.md#external-types).
    func refuseExternal(_ name: String, _ offset: Int) throws {
        if externals.byName[name] != nil {
            throw error(Code.invalidExternal, offset, "':\(name)' is an external type, which has no encoding; only extensions and external types name it.")
        }
    }

    // Resolves fields and constructors like the arguments of an extension.
    func resolveExternals(_ all: [String: GesResolvedDeclaration]) throws {
        inInterface = true
        defer { inInterface = false }
        for external in ownExternals {
            let syntax = external.syntax
            for (index, written) in syntax.fields.enumerated() {
                let field = try resolveField(written, index, .message, all)
                if external.fields.contains(where: { $0.name == field.name }) {
                    throw error(Code.duplicateName, field.offset, "'\(field.name)' is declared twice in ':\(syntax.name)'.")
                }
                external.fields.append(field)
            }

            var signatures: Set<String> = []
            for constructor in syntax.constructors {
                var arguments: [GesResolvedField] = []
                for (index, argument) in constructor.arguments.enumerated() {
                    guard let field = external.fields.first(where: { $0.name == argument.name }) else {
                        throw error(Code.invalidExternal, argument.offset, "The argument '\(argument.name)' is no field of ':\(syntax.name)'; a constructor takes values of its fields.")
                    }
                    if arguments.contains(where: { $0.name == argument.name }) {
                        throw error(Code.duplicateName, argument.offset, "The constructor takes '\(argument.name)' twice.")
                    }
                    arguments.append(argument.alternatives.isEmpty ? field : try resolveField(argument, index, .message, all))
                }

                // The labels decide which constructor a call means, whatever their order.
                let signature = syntax.name + "(" + arguments.map(\.name).sorted(by: GesText.scalarLess).joined(separator: ",") + ")"
                if !signatures.insert(signature).inserted {
                    throw error(Code.duplicateName, constructor.offset, "':\(signature)' is declared twice; the labels of two constructors differ, not only their order.")
                }
                external.constructors.append(arguments)
            }
        }
    }
}
