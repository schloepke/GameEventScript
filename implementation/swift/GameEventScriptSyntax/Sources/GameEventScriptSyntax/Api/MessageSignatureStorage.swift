// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The shared immutable content of a signature, which a value of a Handler holds without allocating.
@_spi(Syntax) public final class GesSignatureStorage: Sendable {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let parameters: [String]
    @_spi(Syntax) public let signatureId: String
    /// Computed once, as every statically shaped send creates its message from this signature.
    @_spi(Syntax) public let isSystemEndpoint: Bool

    init(name: String, parameters: [String], signatureId: String) {
        self.name = name
        self.parameters = parameters
        self.signatureId = signatureId
        isSystemEndpoint = GesNames.systemEndpoint(name)
    }
}
