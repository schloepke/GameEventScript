// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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

extension GesSchemaSet {
    /// The external type of this name without `:`, or nil.
    @_spi(Syntax) public func findExternal(_ name: String) -> GesExternalDeclaration? { externals.byName[name]?.declaration }

    /// An external type of this set with every external type and schema that its fields and constructors reach, each once. A schema
    /// reaches no external type.
    @_spi(Syntax) public func reachedTypes(from external: GesExternalDeclaration) -> (externals: [GesExternalDeclaration], schemas: [GesSchema]) {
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
    @_spi(Syntax) public func scriptFields(
        of external: GesExternalDeclaration,
        _ types: [String: GesHandleType]
    ) -> [(name: String, type: String, element: String?, bound: Int64, exact: Bool)] {
        externals.byName[external.name].map { GesHandleType.scriptFields($0.fields, types) } ?? []
    }
}

final class GesResolvedExternal {
    let syntax: GesSchemaDeclarationSyntax
    let scope: GesFileScope
    var fields: [GesResolvedField] = []
    // The arguments of each constructor.
    var constructors: [[GesResolvedField]] = []
    // The public object, once the set is read.
    @exclusivity(unchecked) @usableFromInline var _declaration: GesExternalDeclaration?
    @_spi(Syntax) public internal(set) var declaration: GesExternalDeclaration? {
        @inlinable get { _declaration }
        _modify { yield &_declaration }
    }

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
    // Whether an external type cannot have the name of a built-in type.
    func isTaken(_ name: String) -> Bool { GesSchemaTypeNames.isBuiltIn(name) && !(isBuiltin && ["Box", "Poly", "Disc"].contains(name)) }

    // Refuses the name of an external type wherever a type needs an encoding (specs/Schemas.md#external-types).
    func refuseExternal(_ name: String, _ offset: Int) throws {
        if externals.byName[name] != nil {
            throw mismatch(name, Code.invalidExternal, offset, "':\(name)' is an external type, which has no encoding; only extensions and external types name it.")
        }
    }

    // Resolves fields and constructors like the arguments of an extension.
    func resolveExternals(_ all: [String: GesResolvedDeclaration]) {
        inInterface = true
        defer { inInterface = false }
        for external in ownExternals {
            let syntax = external.syntax
            // Each name with its first field that is no broken one.
            var fields: [String: GesResolvedField?] = [:]
            // The names that its broken parts may declare.
            var holder: GesResolvedDeclaration?
            if syntax.isIncomplete {
                holder = GesResolvedDeclaration(kind: .schema, name: syntax.name, offset: syntax.offset, scope: self, syntax: syntax, tags: [])
                addPossible(syntax, holder!)
            }
            for (index, written) in syntax.fields.enumerated() {
                if fields[written.name] == nil {
                    fields[written.name] = .some(nil)
                } else {
                    report(error(Code.duplicateName, written.offset, "'\(written.name)' is declared twice in ':\(syntax.name)'."))
                }
                do {
                    let field = try resolveField(written, index, .message, all)
                    external.fields.append(field)
                    if fields[field.name]! == nil { fields[field.name] = field }
                } catch { report(error) }
            }

            var signatures: Set<String> = []
            for constructor in syntax.constructors {
                var names: Set<String> = []
                var arguments: [GesResolvedField] = []
                for (index, argument) in constructor.arguments.enumerated() {
                    do {
                        if !names.insert(argument.name).inserted { throw error(Code.duplicateName, argument.offset, "The constructor takes '\(argument.name)' twice.") }
                        guard let field = fields[argument.name] else {
                            throw missingField(
                                holder,
                                argument.name,
                                Code.invalidExternal,
                                argument.offset,
                                "The argument '\(argument.name)' is no field of ':\(syntax.name)'; a constructor takes values of its fields."
                            )
                        }
                        if let taken = argument.alternatives.isEmpty ? field : try resolveField(argument, index, .message, all) { arguments.append(taken) }
                    } catch { report(error) }
                }

                // The labels decide which constructor a call means, whatever their order.
                let signature = syntax.name + "(" + names.sorted(by: GesText.scalarLess).joined(separator: ",") + ")"
                if !signatures.insert(signature).inserted {
                    report(error(Code.duplicateName, constructor.offset, "':\(signature)' is declared twice; the labels of two constructors differ, not only their order."))
                }
                external.constructors.append(arguments)
            }
        }
    }
}
