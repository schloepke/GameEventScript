// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesNetworkStore {
    /// Whether the store's projection shows the place a change operation names: it takes that place of the type's state or one
    /// above it, by its name, renamed or from inside a Record, and never the whole entry.
    /// - Parameter operation: The operation on the type's state.
    /// - Returns: Whether the view shows it.
    @_spi(Network) public func shows(_ operation: GesChangeOperation) -> Bool { !operation.target.isEntry && view.declaration.shows(type.resolved.state!, operation.target) }
}

extension GesBoundNetwork {
    /// The store a handle reads by the projection it carries; nil without one, also for a projection its type does not have.
    /// - Parameter handle: The handle.
    @_spi(Network) public func readStore(_ handle: GesHandle) -> GesNetworkStore? { readStore(handle.typeName, handle.projection) }
}
