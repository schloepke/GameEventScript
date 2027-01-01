// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The names of extensions, external types and messages as references hold them, and the namespaces of GES.
@_spi(Syntax) public enum GesReferenceNames {
    /// The namespaces of GES's own libraries; they and every namespace below them belong to GES.
    @_spi(Syntax) public static let hostNamespace = "host"
    @_spi(Syntax) public static let geometryNamespace = "geometry"

    @_spi(Syntax) public static func isWithin(_ extensionName: String, _ name: String) -> Bool { extensionName == name || extensionName.hasPrefix(name + ".") }

    static func belongsToGes(_ extensionName: String) -> Bool { isWithin(extensionName, hostNamespace) || isWithin(extensionName, geometryNamespace) }

    @_spi(Syntax) public static func identifier(_ text: String) throws -> String {
        let text = trim(text)
        guard GesNames.plain(text) else { throw GesApiError.invalidArgument("Invalid external field or extension name") }
        return text
    }

    @_spi(Syntax) public static func extensionName(_ text: String) throws -> String {
        let text = trim(text)
        guard GesNames.extensionNamespace(text) else { throw GesApiError.invalidArgument("Invalid extension namespace") }
        return text
    }

    @_spi(Syntax) public static func typeName(_ text: String) throws -> String {
        var text = trim(text)
        if text.hasPrefix(":") { text.removeFirst() }
        guard GesNames.type(text) else { throw GesApiError.invalidArgument("Invalid external type name") }
        return text
    }

    /// An argument label, `_` for nil and an empty one.
    @_spi(Syntax) public static func argumentLabel(_ name: String?) throws -> String {
        let normalized = trim(name ?? "")
        if normalized.isEmpty || normalized == "_" { return "_" }
        guard GesText.isLowerName(normalized) else { throw GesMessageError.invalidParameterName }
        return normalized
    }

    /// A text without the ASCII spaces and tabs around it.
    @_spi(Syntax) public static func trim(_ input: String) -> String {
        let scalars = input.unicodeScalars
        var start = scalars.startIndex
        var end = scalars.endIndex
        while start < end && isSpace(scalars[start].value) { scalars.formIndex(after: &start) }
        while start < end {
            let previous = scalars.index(before: end)
            if !isSpace(scalars[previous].value) { break }
            end = previous
        }
        return String(scalars[start..<end])
    }

    private static func isSpace(_ scalar: UInt32) -> Bool { scalar == 32 || scalar == 9 }
}
