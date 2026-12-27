// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The failure of a generated model's field whose type names details, `:Failure(#blocked) with :Obstacle`
/// (specs/Schemas.md#failures): the reason why the field has no value, and what the failure says about it. A failure without
/// details is its tag alone. `Tag` is the enum of the closed set, or `String` where any tag is allowed, and `Details` the model
/// of the details' schema.
public struct GesModelFailure<Tag, Details> {
    /// The reason.
    public var tag: Tag

    /// What the failure says about its reason, or nil.
    public var details: Details?

    /// Creates a failure from its reason and what it says about it.
    public init(_ tag: Tag, details: Details? = nil) {
        self.tag = tag
        self.details = details
    }
}

/// Failures compare by their reason and their details.
extension GesModelFailure: Equatable where Tag: Equatable, Details: Equatable {}

/// Failures hash their reason and their details.
extension GesModelFailure: Hashable where Tag: Hashable, Details: Hashable {}

/// A failure may cross isolation domains where its reason and its details may.
extension GesModelFailure: Sendable where Tag: Sendable, Details: Sendable {}

/// A failure encodes its reason and its details by their names.
extension GesModelFailure: Encodable where Tag: Encodable, Details: Encodable {}

/// A failure decodes its reason and its details by their names.
extension GesModelFailure: Decodable where Tag: Decodable, Details: Decodable {}
