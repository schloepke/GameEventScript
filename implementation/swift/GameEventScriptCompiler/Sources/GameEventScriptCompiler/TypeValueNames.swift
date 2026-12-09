// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The canonical reference text of `:Type(reference)` from the type name the binder keeps (specs/Language.md#type-values).
enum GesTypeValueNames {
    // `number` → `:Number`, `quantity:m/s` → `:Quantity(m/s)`, `@Drone(:View)` stays, `Unit` → `:Unit`; nil for a name no
    // type value holds, such as `:Nothing`, `:Record`, a versioned handle `@Drone~` or a union.
    static func referenceText(_ typeName: String) -> String? {
        guard let first = typeName.utf8.first else { return nil }
        if typeName.hasPrefix("quantity:") { return parse(":Quantity(" + typeName.dropFirst("quantity:".count) + ")") }
        if first == UInt8(ascii: "@") { return parse(typeName) }
        if GesNames.lower(first) {
            let pascal = typeName.prefix(1).uppercased() + typeName.dropFirst()
            return GesTypeReferenceText.isBuiltInName(pascal) && pascal != "Quantity" && GesSyntaxBinder.builtinTypeNames.contains(pascal) ? parse(":" + pascal) : nil
        }
        return GesTypeReferenceText.isCustomName(typeName) ? parse(":" + typeName) : nil
    }

    private static func parse(_ text: String) -> String? { GesTypeReferenceText.parse(text)?.text }
}
