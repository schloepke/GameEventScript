// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// A function or predicate that an `extension` block of a schema source declares: the arguments a script calls it with and the
/// types of its result. A declaration describes: a compiler imports it, and no Program,
/// Host or registry reads it (specs/Schemas.md#extensions).
public final class GesExtensionDeclaration: Sendable {
    /// The module of the source whose block declares it; empty when that source names none. Blocks of one namespace may stand in
    /// several modules (specs/Schemas.md#schema-modules).
    public let module: String
    /// The namespace without the leading `:`, its segments joined by dots, such as `navigation.core`.
    public let namespace: String
    /// The name of the function or predicate.
    public let name: String
    /// Whether it is declared as a predicate.
    public let isPredicate: Bool
    /// The arguments in the order a call writes them. A default, key or block marker never stands on one.
    public let arguments: [GesSchemaFieldInfo]
    /// The types of the result: one, or the alternatives of a union in source order. That of a predicate is one Boolean, that of
    /// a function called for its effect one Nothing.
    public let result: [GesSchemaType]
    /// Whether the result may be nothing because it is written `optional`; always true for a predicate.
    public let isResultOptional: Bool
    /// The identity a call and a registry use: the namespace, the name and the ordered argument labels.
    public let reference: GesExtensionReference

    init(_ declaration: GesResolvedExtension) throws {
        let syntax = declaration.syntax
        module = declaration.scope.module
        namespace = declaration.namespace
        name = syntax.name
        isPredicate = syntax.isPredicate
        arguments = declaration.arguments.map { GesSchemaFieldInfo($0, []) }
        result = declaration.result.map { GesSchemaType($0) }
        isResultOptional = syntax.isPredicate || syntax.resultOptional
        reference = try GesExtensionReference(extensionName: declaration.namespace, functionName: syntax.name, argumentLabels: syntax.labels)
    }
}

final class GesResolvedExtension {
    let namespace: String
    let syntax: GesSchemaExtensionMemberSyntax
    let scope: GesFileScope
    var arguments: [GesResolvedField] = []
    var result: [GesResolvedType] = []

    init(_ namespace: String, _ syntax: GesSchemaExtensionMemberSyntax, _ scope: GesFileScope) {
        self.namespace = namespace
        self.syntax = syntax
        self.scope = scope
    }
}

// The namespaces, names and signatures that the extension blocks of a set declare, each with its first location, since any
// block of any source may add to a namespace (specs/Schemas.md#extensions).
struct GesExtensionNames {
    var ordered: [GesResolvedExtension] = []
    var namespaces: [String: GesSourceLocation] = [:]
    // By namespace and name joined with a dot, as a nested namespace would be written.
    var names: [String: (isPredicate: Bool, location: GesSourceLocation)] = [:]
    var signatures: [String: GesSourceLocation] = [:]
}

extension GesFileScope {
    // Declares the members of one block: a signature stands once in the set, a name is a function or a predicate, and none is
    // a namespace as well, since `:a.b.c` names the function `c` of `:a.b`, never a member of the result of `:a.b`.
    func declareExtension(_ declaration: GesSchemaDeclarationSyntax, _ names: inout GesExtensionNames) {
        // Every namespace above the declared one is one too; one of a single segment equals no function.
        let segments = declaration.name.split(separator: ".")
        for count in 1...max(1, segments.count) where count > 1 {
            let name = segments[..<count].joined(separator: ".")
            if let function = names.names[name] {
                let message = "':\(name)' is a \(function.isPredicate ? "predicate" : "function") at \(Self.place(function.location)); a namespace of its name would hide members of its result."
                report(error(Code.duplicateName, declaration.offset, message, other: function.location))
            }
            if names.namespaces[name] == nil { names.namespaces[name] = location(declaration.offset) }
        }
        for member in declaration.extensionMembers {
            let location = location(member.offset)
            let path = declaration.name + "." + member.name
            let signature = path + "(" + member.labels.joined(separator: ",") + ")"
            if let first = names.signatures[signature] {
                report(error(Code.duplicateName, member.offset, "':\(signature)' is declared twice, first at \(Self.place(first)).", other: first))
            } else if let other = names.names[path], other.isPredicate != member.isPredicate {
                report(error(Code.duplicateName, member.offset, "':\(path)' is a \(other.isPredicate ? "predicate" : "function") at \(Self.place(other.location)); one name is not both.", other: other.location))
            } else if let space = names.namespaces[path] {
                report(error(Code.duplicateName, member.offset, "':\(path)' is a namespace at \(Self.place(space)), whose functions a call could not tell from members of a result.", other: space))
            }
            if names.signatures[signature] == nil { names.signatures[signature] = location }
            if names.names[path] == nil { names.names[path] = (member.isPredicate, location) }
            let resolved = GesResolvedExtension(declaration.name, member, self)
            names.ordered.append(resolved)
            ownExtensions.append(resolved)
        }
    }

    // Resolves arguments and results like those of a message, without lets; what a named type or schema holds stays unchecked
    // here, also an anchor that looks for a record around it.
    func resolveExtensions(_ all: [String: GesResolvedDeclaration]) {
        inInterface = true
        defer { inInterface = false }
        for declared in ownExtensions {
            let syntax = declared.syntax
            var names: Set<String> = []
            for (index, argument) in syntax.arguments.enumerated() {
                if !names.insert(argument.name).inserted {
                    report(error(Code.duplicateName, argument.offset, "'\(argument.name)' is declared twice in ':\(declared.namespace).\(syntax.name)'."))
                }
                do { declared.arguments.append(try resolveField(argument, index, .message, all)) } catch { report(error) }
            }
            if syntax.isPredicate {
                declared.result = [
                    GesResolvedType(
                        kind: .boolean,
                        unit: .none,
                        tags: nil,
                        max: nil,
                        element: nil,
                        constraints: GesResolvedConstraints(),
                        axes: nil,
                        reference: nil,
                        referenceName: "",
                        offset: syntax.offset
                    )
                ]
                continue
            }
            do {
                declared.result = try resolveUnion(syntax.result, all, parts: true)
                if syntax.resultOptional && declared.result.count > 1 && declared.result.contains(where: { $0.kind == .nothing }) {
                    throw error(Code.invalidUnion, syntax.resultOffset, "A union with Nothing already holds an absent value; it is not optional as well.")
                }
            } catch { report(error) }
        }
        // The set holds the extensions and external types while it loads; each holds this scope, which therefore lets go of them.
        if declaresInterface && !resolvesParties { releaseNames() }
        ownExtensions = []
        ownExternals = []
    }
}
