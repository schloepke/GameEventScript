// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// How an import takes messages: not at all, as those the host delivers or as those it takes.
@_spi(Syntax) public enum GesImportDirection: Sendable {
    case none
    case inbound
    case outbound
}

/// What an item of an import names.
@_spi(Syntax) public enum GesImportItemKind: Sendable {
    case module
    case message
    case type
    case handle
    case `extension`
}

/// A name with its tokens' place: the item of an import, a module after `from`, a label or a word of the statement.
@_spi(Syntax) public struct GesImportName: Sendable {
    @_spi(Syntax) public let text: String
    @_spi(Syntax) public let line: Int
    @_spi(Syntax) public let column: Int
    @_spi(Syntax) public let endLine: Int
    @_spi(Syntax) public let endColumn: Int

    @_spi(Syntax) public init(text: String, line: Int, column: Int, endLine: Int, endColumn: Int) {
        self.text = text
        self.line = line
        self.column = column
        self.endLine = endLine
        self.endColumn = endColumn
    }
}

/// One item of an import. The name is plain: without the `:` or `@` it is written with.
@_spi(Syntax) public struct GesImportItem: Sendable {
    @_spi(Syntax) public let kind: GesImportItemKind
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public fileprivate(set) var place: GesImportName
}

/// What an import statement says (specs/Language.md#imports), read from its node of a syntax tree. The Compiler reads the
/// imports of sources with it and those of the host, which are the same text without the word `import`.
@_spi(Syntax) public struct GesImportSyntax: Sendable {
    @_spi(Syntax) public private(set) var direction = GesImportDirection.none
    @_spi(Syntax) public private(set) var items: [GesImportItem] = []
    /// The word `partial`, if it is written.
    @_spi(Syntax) public private(set) var partial: GesImportName?
    /// The labels of `leading (...)`, nil without it.
    @_spi(Syntax) public private(set) var leading: [GesImportName]?
    /// The word `leading`, if it is written.
    @_spi(Syntax) public private(set) var leadingWord: GesImportName?
    /// The module after `from`, if one is named.
    @_spi(Syntax) public private(set) var origin: GesImportName?

    /// Reads the imports of a source in order. A statement with a syntax error is an error node and not among them.
    @_spi(Syntax) public static func readAll(_ tree: GesSyntaxTree) -> [GesImportSyntax] { tree.root.children.filter { $0.kind == .importDeclaration }.map { GesImportSyntax(tree, $0) } }

    init(_ tree: GesSyntaxTree, _ node: GesSyntaxNode) {
        let tokens = tree.tokens

        func name(_ start: Int, _ end: Int) -> GesImportName {
            .init(text: tokens[start..<end].map(\.text).joined(), line: tokens[start].line, column: tokens[start].column, endLine: tokens[end - 1].endLine, endColumn: tokens[end - 1].endColumn)
        }

        var position = node.firstToken + 1
        if tree.roles[position] == .keyword {
            direction = tokens[position].text == "inbound" ? .inbound : .outbound
            position += 1
        }
        while position < node.endToken {
            let kind = tokens[position].kind
            if kind == .newLine || kind == .comma {
                position += 1
                continue
            }
            if tree.roles[position] == .keyword {
                switch tokens[position].text {
                case "partial":
                    partial = name(position, position + 1)
                    position += 1
                case "leading":
                    leadingWord = name(position, position + 1)
                    var labels: [GesImportName] = []
                    position += 1
                    while tokens[position].kind != .rightParen {
                        if tree.roles[position] == .parameter { labels.append(name(position, position + 1)) }
                        position += 1
                    }
                    leading = labels
                    position += 1
                default:
                    origin = name(position + 1, node.endToken)
                    position = node.endToken
                }
                continue
            }
            var end = position + 1
            while end < node.endToken && tokens[end].kind == .dot { end += 2 }
            let place = name(position, end)
            let sigil = place.text.utf8.first == 58 || place.text.utf8.first == 64
            let item: GesImportItemKind =
                switch kind {
                case .message: .message
                case .typeName: .type
                case .handleTypeName: .handle
                default: sigil ? .extension : .module
                }
            items.append(.init(kind: item, name: sigil ? String(place.text.dropFirst()) : place.text, place: place))
            position = end
        }
    }

    /// Reads an import of the host: the text of one import without the word `import`. Lines and columns count in that text.
    @_spi(Syntax) public static func parse(_ text: String) -> (GesImportSyntax?, GesSyntaxDiagnostic?) {
        let tree = GesSyntaxParser.parse(word + text)
        var error = tree.diagnostics.first
        if error == nil {
            if tree.root.children.count == 1 && tree.root.children[0].kind == .importDeclaration { return (GesImportSyntax(tree, tree.root.children[0]).shifted(), nil) }
            let second = tree.tokens[tree.root.children.count > 1 ? tree.root.children[1].firstToken : 0]
            error = .init(
                code: GesSyntaxDiagnostic.syntax,
                message: "Each text holds one import, without the word 'import'.",
                line: second.line,
                column: second.column,
                endLine: second.endLine,
                endColumn: second.endColumn,
                moduleName: ""
            )
        }
        return (
            nil,
            error.map {
                let moved = moved(.init(text: "", line: $0.line ?? 1, column: $0.column ?? 1, endLine: $0.endLine ?? 1, endColumn: $0.endColumn ?? 1))
                return .init(
                    code: $0.code,
                    message: $0.message,
                    line: $0.line,
                    column: moved.column,
                    endLine: $0.endLine,
                    endColumn: moved.endColumn,
                    moduleName: "",
                    symbol: $0.symbol
                )
            }
        )
    }

    private static let word = "import "

    private static func shifted(_ line: Int?, _ column: Int) -> Int { line == 1 ? max(1, column - word.utf8.count) : column }

    private static func moved(_ name: GesImportName) -> GesImportName {
        .init(text: name.text, line: name.line, column: shifted(name.line, name.column), endLine: name.endLine, endColumn: shifted(name.endLine, name.endColumn))
    }

    private func shifted() -> GesImportSyntax {
        var result = self
        for index in items.indices { result.items[index].place = Self.moved(items[index].place) }
        result.partial = partial.map(Self.moved)
        result.leading = leading?.map(Self.moved)
        result.leadingWord = leadingWord.map(Self.moved)
        result.origin = origin.map(Self.moved)
        return result
    }
}
