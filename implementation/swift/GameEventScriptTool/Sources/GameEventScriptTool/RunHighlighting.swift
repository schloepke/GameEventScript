// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// CLI presentation policy; all syntax recognition lives in the standalone package.
final class RunHighlighting {
    private let source = try! GesSyntaxHighlighter()
    private let assembly = try! GesSyntaxHighlighter(language: .gesa)
    private let document = try! whole(.gesd)

    // Files are formatted or shown whole, so their highlighting has no input limit and reads documents with the limits of stores.
    static func whole(_ language: GesSyntaxLanguage) throws -> GesSyntaxHighlighter {
        let limits = GesDocumentLimits.stores
        return try GesSyntaxHighlighter(language: language, maxInputLength: Int.max, maxDocumentScalars: limits.maxInputScalars, maxDocumentItems: limits.maxItems)
    }

    static func paint(_ text: String, _ color: Int) -> String { "\u{1b}[\(color)m" + text + "\u{1b}[0m" }

    func render(_ text: String) -> String { (try? GesAnsiRenderer.render(text, spans: source.highlight(text).spans)) ?? text }

    func renderAssembly(_ text: String) -> String { (try? GesAnsiRenderer.render(text, spans: assembly.highlight(text).spans)) ?? text }

    func renderDocument(_ text: String) -> String { (try? GesAnsiRenderer.render(text, spans: document.highlight(text).spans)) ?? text }
}
