// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A generated model of one schema (specs/PublicApi.md#schema-code-generation), which a resolver may answer as it is
/// (`GesHandleResolveCall.setState(_:version:)`). Generated models with values conform; the host trusts that their values
/// fit the schema they name.
public protocol GesModel {
    /// The name of the model's schema, without the colon.
    static var schemaName: String { get }

    /// The hash of the model's schema, which must equal the hash of the schema the host knows by that name.
    static var schemaHash: UInt64 { get }

    /// The model as a plain GES Record of its fields, with the computed fields at every depth and without absent optional
    /// fields, as the host keeps a state.
    func toGesValue() -> GesValue

    /// The model as a plain GES Record of only its stored fields, at every depth, without absent optional fields.
    func toStoredValue() -> GesValue

    /// Reads a Record of the model's schema, or a Map of only its fields. What `toGesValue()` and `toStoredValue()` give both
    /// read back to an equal model, since a model stores no computed fields.
    /// - Throws: `GesWireError` with the code and path of the value path when the value does not convert.
    init(gesValue: GesValue) throws(GesWireError)
}

/// A generated model of one GES message (specs/Schemas.md#generic-code-over-models): every generated message model and the
/// model of every message set with parameters, whose message is the envelope named after the set. Generic code builds and
/// reads its messages through this protocol, such as a registry of handlers by message name.
public protocol GesMessageModel {
    /// The declared name of the model's message, as `GameEventScriptMessage.name` gives it.
    static var messageName: String { get }

    /// The hash of the model's message or message set, which wire code of it carries too.
    static var schemaHash: UInt64 { get }

    /// Reads a GES message with every argument in declared order under its label, as `toMessage()` gives it; absent optional
    /// fields inside its Records may be left out or nothing.
    /// - Throws: `GesWireError` with the code and path of the value path when the message does not convert; a message of
    ///   another name is `wire.typeMismatch` at the empty path.
    init(message: GameEventScriptMessage) throws(GesWireError)

    /// The model as its GES message, named `messageName`, which `init(message:)` reads back to an equal model.
    func toMessage() -> GameEventScriptMessage
}
