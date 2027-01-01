// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// How the extensions a registry offers differ from the declared ones.
public enum GesExtensionIssueKind: Sendable {
    /// A schema declares the function or predicate, but the registry does not resolve it.
    case missing
    /// The registry lists the function or predicate, but no checked namespace declares it.
    case undeclared
}

/// One difference that ``GesSchemaSet/checkExtensions(_:namespaces:)`` found between declared extensions and a registry.
public struct GesExtensionIssue: Sendable {
    /// What is wrong.
    public let kind: GesExtensionIssueKind
    /// The function or predicate: the declared one that is missing, or the registry's one that is not declared.
    public let reference: GesExtensionReference
}

extension GesSchemaSet {
    /// Compares the declared ``extensions`` with what a registry offers, by namespace, name and ordered labels
    /// (specs/PublicApi.md#registry-check). Meant for a test of the embedding; no host calls it.
    ///
    /// - Parameters:
    ///   - registry: The registry as the host gets it. One that lists no ``GesExtensionRegistry/references`` is checked for missing
    ///     functions only.
    ///   - namespaces: The namespaces the registry is to implement, such as `navigation.core`, each without those below it; none
    ///     means all that the set declares. Whatever else the registry lists is undeclared.
    /// - Returns: The missing functions in source order, then the undeclared ones by their signature; empty when both sides agree.
    /// - Throws: `GesApiError.invalidArgument` when the set declares nothing in one of the namespaces, or an error of the registry.
    public func checkExtensions(_ registry: any GesExtensionRegistry, namespaces: [String] = []) throws -> [GesExtensionIssue] {
        for name in namespaces where !extensions.contains(where: { $0.namespace.unicodeScalars.elementsEqual(name.unicodeScalars) }) {
            throw GesApiError.invalidArgument("The schemas declare no extension namespace '\(name)'.")
        }
        let declared = Set(namespaces.isEmpty ? extensions.map(\.namespace) : namespaces)

        var issues: [GesExtensionIssue] = []
        var signatures: Set<String> = []
        for declaration in extensions where declared.contains(declaration.namespace) {
            signatures.insert(declaration.reference.signatureID)
            if try registry.resolve(declaration.reference) == nil { issues.append(.init(kind: .missing, reference: declaration.reference)) }
        }

        guard let references = registry.references else { return issues }
        var undeclared: [String: GesExtensionReference] = [:]
        for reference in references where !signatures.contains(reference.signatureID) { undeclared[reference.signatureID] = reference }
        return issues + undeclared.sorted { $0.key < $1.key }.map { .init(kind: .undeclared, reference: $0.value) }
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
