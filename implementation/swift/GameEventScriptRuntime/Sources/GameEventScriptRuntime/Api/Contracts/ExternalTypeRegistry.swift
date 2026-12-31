// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Host-side resolver for executable external constructors.
public protocol GesExternalTypeRegistry {
    /// Resolves a constructor reference, or returns nil when unavailable. Resolver errors propagate through linking.
    func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)?

    /// The external types whose constructors the registry resolves and whose values the application makes, in no particular order,
    /// or nil, the default, when it cannot list them. Only ``GesSchemaSet/checkExternalTypes(_:types:)`` reads it, never a load or a
    /// call.
    ///
    /// A registry in front of another one lists the types of both, or gives nil when the other cannot list its own. An
    /// implementation needs exactly this type, Optional included, unless the registry is a ``GesExternalTypeCatalog`` too, whose
    /// types it then lists.
    var types: [GesExternalTypeDefinition]? { get }
}

extension GesExternalTypeRegistry {
    /// Nil: the registry cannot list its types.
    public var types: [GesExternalTypeDefinition]? { nil }
}

extension GesExternalTypeRegistry where Self: GesExternalTypeCatalog {
    /// The types of the catalog the registry is too.
    public var types: [GesExternalTypeDefinition]? { (self as any GesExternalTypeCatalog).types }
}
