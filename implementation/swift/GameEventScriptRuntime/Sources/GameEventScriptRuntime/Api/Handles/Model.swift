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

    /// The model as a plain GES Record of its fields, with the computed fields at every depth.
    func toGesValue() -> GesValue

    /// The model as a plain GES Record of only its stored fields, at every depth.
    func toStoredValue() -> GesValue
}
