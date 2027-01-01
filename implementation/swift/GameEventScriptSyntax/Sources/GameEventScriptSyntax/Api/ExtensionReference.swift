// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Normalized extension namespace, function and ordered argument labels used during host linking.
public struct GesExtensionReference: Sendable {
    /// Normalized lowercase extension namespace, whose segments are joined by dots, such as `navigation.core`.
    public let extensionName: String
    /// Normalized lowercase function name.
    public let functionName: String
    /// Ordered external labels; _ denotes a positional argument.
    public let argumentLabels: [String]
    /// Canonical namespace.function(labels) identity.
    public let signatureID: String

    /// Validates and normalizes the dotted namespace, function and parameter labels.
    ///
    /// - Throws: An API or message error for invalid identifiers.
    public init(extensionName: String, functionName: String, argumentLabels: [String] = []) throws {
        self.extensionName = try GesReferenceNames.extensionName(extensionName)
        self.functionName = try GesReferenceNames.identifier(functionName)
        self.argumentLabels = try argumentLabels.map { try GesReferenceNames.argumentLabel($0) }
        signatureID = self.extensionName + "." + self.functionName + "(" + self.argumentLabels.joined(separator: ",") + ")"
    }

    /// The reference of a Program's import name, whose last dot separates the function, or nil for a name without one.
    @_spi(Syntax) public static func fromImport(_ name: String, _ argumentLabels: [String]) throws -> Self? {
        guard let separator = name.lastIndex(of: "."), separator != name.startIndex, name.index(after: separator) != name.endIndex else { return nil }
        return try .init(extensionName: String(name[..<separator]), functionName: String(name[name.index(after: separator)...]), argumentLabels: argumentLabels)
    }
}
