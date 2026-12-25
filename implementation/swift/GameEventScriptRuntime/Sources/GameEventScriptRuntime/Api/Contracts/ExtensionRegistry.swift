// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Host-side resolver for executable extension imports.
public protocol GesExtensionRegistry {
    /// Resolves the exact extension reference, or returns nil when unavailable. Resolver errors propagate through
    /// linking.
    func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)?

    /// The references of all functions the registry resolves, in no particular order, or nil, the default, when it cannot list
    /// them. Only ``GesSchemaSet/checkExtensions(_:namespaces:)`` reads it, never a load or a call.
    ///
    /// A registry in front of another one lists the members of both, or gives nil when the other cannot list its own. An
    /// implementation needs exactly this type, Optional included: a property of another one leaves the default in place.
    var references: [GesExtensionReference]? { get }
}

extension GesExtensionRegistry {
    /// A registry that does not implement the list cannot list its functions.
    public var references: [GesExtensionReference]? { nil }
}

// The registry of a host without extensions: absence is an empty registry, as in C#, so the Context's registry is never nil.
struct GesEmptyExtensionRegistry: GesExtensionRegistry {
    func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { nil }

    var references: [GesExtensionReference]? { [] }
}
