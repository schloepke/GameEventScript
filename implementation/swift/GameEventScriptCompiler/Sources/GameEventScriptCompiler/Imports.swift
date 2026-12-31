// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime

/// A message that an import brings, in the direction the import names (specs/Language.md#imports).
public final class GesImportedMessage: CustomStringConvertible, Sendable {
    /// The declaration: a message, or a message set with parameters, whose envelope message is imported.
    public let schema: GesSchema
    /// The signature with which the message arrives or is sent: the labels of ``leading``, then the declared ones. An unlabeled
    /// argument is `_`, and the envelope message of a set ends with `message`.
    public let signature: GesMessageSignature
    /// Whether the host delivers the message with just the arguments a handler names, written `partial`; always false for an outbound
    /// message.
    public let isPartial: Bool
    /// The labels of the arguments the host puts before the declared ones, written `leading (...)`; empty for an outbound message.
    public let leading: [String]
    /// Whether the host takes the message with any arguments, written `by name`; always false for an inbound message.
    public let isByName: Bool

    init(_ schema: GesSchema, isPartial: Bool, leading: [String], isByName: Bool) {
        self.schema = schema
        self.isPartial = isPartial
        self.leading = leading
        self.isByName = isByName
        // The declared labels are distinct and those before them are not among them, which the resolver checked.
        signature = (try? GesMessageSignature(name: schema.name, parameters: leading + Self.labels(schema))) ?? .empty
    }

    // The labels of a declared message as its own signature has them.
    static func labels(_ schema: GesSchema) -> [String] {
        let labels = schema.fields.map { $0.isUnlabeled ? GesMessageSignature.unlabeledParameterName : $0.name }
        return schema.kind == .messages ? labels + ["message"] : labels
    }

    static func text(_ inbound: Bool, _ name: String, _ isPartial: Bool, _ leading: [String], _ isByName: Bool) -> String {
        (inbound ? "inbound " : "outbound ") + written(name, isPartial, leading, isByName)
    }

    private static func written(_ name: String, _ isPartial: Bool, _ leading: [String], _ isByName: Bool) -> String {
        name + (isPartial ? " partial" : "") + (leading.isEmpty ? "" : " leading (" + leading.joined(separator: ", ") + ")") + (isByName ? " by name" : "")
    }

    /// The import as a script writes it, such as `Hit partial leading (drone)`, without its direction.
    public var description: String { Self.written(schema.name, isPartial, leading, isByName) }
}

/// What the imports of a compilation bring, those written in its sources and those of the host together (specs/Language.md#imports).
/// Declarations stand in the order of the schema set, and behind them those of the modules that GES ships.
public struct GesImports: Sendable {
    /// The schemas and projections a script may name, those that imported ones reach included.
    public let schemas: [GesSchema]
    /// The external types a script may name, those that imported ones reach included.
    public let externalTypes: [GesExternalDeclaration]
    /// The handle types a script may name, their roots included.
    public let handleTypes: [GesHandleType]
    /// The imported extension functions and predicates.
    public let extensions: [GesExtensionDeclaration]
    /// The messages the host delivers.
    public let inbound: [GesImportedMessage]
    /// The messages the host accepts, by `emit` or `publish` alike.
    public let outbound: [GesImportedMessage]

    static let empty = GesImports(schemas: [], externalTypes: [], handleTypes: [], extensions: [], inbound: [], outbound: [])
}
