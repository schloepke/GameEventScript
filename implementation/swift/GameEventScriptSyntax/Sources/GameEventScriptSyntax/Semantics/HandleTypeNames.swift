// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Static handle type names as the binder keeps them: `@Name`, `@Name~`, `@Name(:P)`, `@Name(:P)~` and unions joined
// with `|`, as GesHandleTypeNames of the C# compiler (specs/Language.md#handles, #projections).
@_spi(Syntax) public enum GesHandleTypeNames {
    // Whether a declared or static type names a handle type or a union, which is only of handle types.
    @_spi(Syntax) public static func isHandleType(_ typeName: String?) -> Bool {
        guard let typeName, let first = typeName.unicodeScalars.first else { return false }
        return first == "@" || typeName.unicodeScalars.contains("|")
    }

    // The handle meta members (specs/Language.md#handle-meta-members), which read the identity and the local view of a handle.
    static func isKnownMetaMember(_ member: String) -> Bool {
        ["@id", "@version", "@root", "@part", "@cached", "@resolved", "@missing"].contains(member)
    }

    // The alternatives of a type name in source order.
    @_spi(Syntax) public static func alternatives(_ typeName: String) -> [String] { typeName.split(separator: "|", omittingEmptySubsequences: false).map(String.init) }

    // The name without `@` and projection and whether `~` requires a version.
    @_spi(Syntax) public static func split(_ alternative: String) -> (name: String, versioned: Bool) {
        var scalars = Substring(alternative).unicodeScalars
        let versioned = scalars.last == "~"
        if versioned { scalars.removeLast() }
        if scalars.first == "@" { scalars.removeFirst() }
        if let open = scalars.firstIndex(of: "(") { scalars = scalars[..<open] }
        return (String(scalars), versioned)
    }

    // The projection an alternative reads through, without `:`, or "" for the full view.
    @_spi(Syntax) public static func projection(_ alternative: String) -> String {
        let scalars = Substring(alternative).unicodeScalars
        guard let open = scalars.firstIndex(of: "(") else { return "" }
        var start = scalars.index(after: open)
        if start < scalars.endIndex, scalars[start] == ":" { start = scalars.index(after: start) }
        let close = scalars[open...].firstIndex(of: ")") ?? scalars.endIndex
        return String(scalars[start..<max(start, close)])
    }

    // Whether any alternative reads through a projection.
    @_spi(Syntax) public static func hasProjection(_ typeName: String) -> Bool { typeName.unicodeScalars.contains("(") }

    // An alternative as written in source: a handle type as is, any other type with its `:` and its capitalized name,
    // such as `:Number` for the binder's `number`.
    static func sourceName(_ alternative: String) -> String {
        guard let first = alternative.first, first != "@" else { return alternative }
        return ":" + first.uppercased() + alternative.dropFirst()
    }

    // The alternatives' names without `@`, in source order.
    @_spi(Syntax) public static func names(_ typeName: String) -> [String] { alternatives(typeName).map { split($0).name } }

    // Whether the alternatives share a root and one of them has no part, so its `id` is a root without a part.
    @_spi(Syntax) public static func hasRootWithoutPart(_ typeName: String, _ handleTypes: [String: GesHandleType]) -> Bool {
        guard commonRoot(typeName, handleTypes) != nil else { return false }
        return alternatives(typeName).contains { handleTypes[split($0).name]?.part == nil }
    }

    // The alternatives' names whose id, or whose root's id, holds several values (specs/Schemas.md#ids-of-several-values), in
    // source order; nil when none does.
    @_spi(Syntax) public static func idValueTypes(_ typeName: String, _ handleTypes: [String: GesHandleType]) -> [String]? {
        let names = alternatives(typeName).map { split($0).name }.filter { handleTypes[$0]?.holdsIdValues == true }
        return names.isEmpty ? nil : names
    }

    // The root type all alternatives share, or nil when one is no declared type with a root or the roots differ.
    @_spi(Syntax) public static func commonRoot(_ typeName: String, _ handleTypes: [String: GesHandleType]) -> GesHandleType? {
        var common: GesHandleType?
        for alternative in alternatives(typeName) {
            guard let type = handleTypes[split(alternative).name], let root = type.root else { return nil }
            if let common, common.name != root.name { return nil }
            common = root
        }
        return common
    }
}
