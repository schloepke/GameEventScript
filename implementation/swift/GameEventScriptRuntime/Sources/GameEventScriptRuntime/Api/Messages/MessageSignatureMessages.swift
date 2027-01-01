// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesMessageSignature {
    /// Whether the concrete message has this name and ordered label identity.
    public func matches(_ message: GameEventScriptMessage) -> Bool { GesText.scalarEqual(signatureId, message.signatureId) }

    /// Binds ordered values to this signature, or returns nil for an empty name, a system endpoint or wrong arity.
    public func makeMessage(_ arguments: [GesValue]) -> GameEventScriptMessage? {
        guard !name.isEmpty, !storage.isSystemEndpoint, arguments.count == parameters.count else { return nil }
        return GameEventScriptMessage(normalizedName: name, arguments: GesMessageArguments(normalizedNames: parameters, values: arguments), signatureId: signatureId, tags: .empty)
    }

    /// Binds ordered values to this signature with already checked delivery tags, or returns nil for an empty name, a
    /// system endpoint or wrong arity.
    ///
    /// Neither the name, the labels nor the tags are checked again, and the values and tags are shared, not copied, so a
    /// signature and tags held for the life of a program, as generated message types hold them, make each message cost
    /// one allocation. The result equals, hashes and serializes exactly like the message created with the same name,
    /// arguments and tags.
    public func makeMessage(_ arguments: [GesValue], tags: GesMessageTags) -> GameEventScriptMessage? {
        guard !name.isEmpty, !storage.isSystemEndpoint, arguments.count == parameters.count else { return nil }
        return GameEventScriptMessage(normalizedName: name, arguments: GesMessageArguments(normalizedNames: parameters, values: arguments), signatureId: signatureId, tags: tags)
    }

    /// Binds ordered values to this signature, throwing when a concrete message cannot be created.
    public func withArguments(_ arguments: [GesValue]) throws -> GameEventScriptMessage {
        guard !storage.isSystemEndpoint else { throw GesMessageError.invalidName }
        guard let message = makeMessage(arguments) else { throw GesMessageError.argumentCountMismatch }
        return message
    }
}

/// Codable as the Handler value object of the V1 value JSON, as `GesValue.handler(_:)` writes it.
extension GameEventScriptSyntax.GesMessageSignature: Swift.Codable {
    /// Writes the signature as the Handler value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try GesValue.handler(self).encode(to: encoder) }

    /// Reads a Handler value object; any other value is `DecodingError.typeMismatch`.
    public init(from decoder: any Decoder) throws {
        guard let signature = try GesValue(from: decoder).signatureValue else {
            throw DecodingError.typeMismatch(GesMessageSignature.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value is no Handler."))
        }
        self = signature
    }
}
