// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The tokens and comments of a source as the formatter needs them, and its parts, by which it compares two sources.
struct GesLayoutSource {
    // A node, entry or value of the source with its first token and a number that belongs to its kind, such as that behind its last token.
    struct Part: Equatable {
        enum Kind: Equatable {
            case node(GesSyntaxNodeKind)
            case item
            case value(Int)
            case store(GesStoreItemKind)
        }

        let kind: Kind
        let start: Int
        let count: Int
    }

    let text: String
    let bytes: [UInt8]
    var tokens: [GesLayoutToken] = []
    // The parts of the source in the order of their starts.
    var shape: [Part] = []
    var errors: [GesFormatError] = []
    var breaks: UInt8 = 0
    var hasSpace = false

    private init(_ text: String) {
        self.text = text
        bytes = Array(text.utf8)
    }

    static func read(_ text: String, _ kind: GesSourceKind) -> GesLayoutSource {
        var source = Self(text)
        switch kind {
        case .script: source.readScript()
        case .schema: source.readSchema()
        case .document: source.readDocument()
        }
        return source
    }

    mutating func add(_ kind: GesLayoutKind, _ start: Int, _ end: Int, _ flags: GesLayoutFlags = []) {
        var kind = kind
        // A word of the language behind a dot or before a colon is a name.
        if let last = tokens.last, breaks == 0 {
            if last.kind == .dot && (kind == .keyword || kind == .joint || kind == .else) {
                kind = .word
            } else if kind == .colon && (last.kind == .keyword || last.kind == .joint || last.kind == .else) {
                tokens[tokens.count - 1].kind = .word
            }
        }
        tokens.append(GesLayoutToken(kind: kind, start: start, end: end, flags: flags, breaks: breaks, hasSpace: hasSpace))
        breaks = 0
        hasSpace = false
    }

    // Notes the white space and adds the comments of a part of the text that holds nothing else.
    mutating func addTrivia(_ start: Int, _ end: Int) {
        var index = start
        while index < end {
            if GesTextBytes.isLineBreak(bytes[index]) {
                index += bytes[index] == 13 && index + 1 < bytes.count && bytes[index + 1] == 10 ? 2 : 1
                if breaks < 2 { breaks += 1 }
                hasSpace = false
            } else if GesTextBytes.isComment(bytes, index) {
                let next = GesTextBytes.lineEnd(bytes, index)
                var last = next
                while GesTextBytes.isInlineSpace(bytes[last - 1]) { last -= 1 }
                add(.comment, index, last)
                index = next
            } else {
                hasSpace = true
                index += 1
            }
        }
    }

    // Scripts.

    private mutating func readScript() {
        let tree = GesSyntaxParser.parse(text)
        if !tree.diagnostics.isEmpty {
            let places = GesTextLines(bytes)
            errors = tree.diagnostics.map { GesFormatError(code: $0.code, message: $0.message, start: places.offset(line: $0.line, column: $0.column), end: places.offset(line: $0.endLine, column: $0.endColumn)) }
            return
        }
        var marks = Marks(tree)
        marks.mark(tree.root, &shape)
        // Whether each open bracket is a brace.
        var braces: [Bool] = []
        for (index, token) in tree.tokens.enumerated() {
            addTrivia(index == 0 ? GesTextBytes.start(bytes) : token.fullStart, token.start)
            if token.kind == .newLine { addTrivia(token.start, token.end) }
            if token.kind == .newLine || token.kind == .endOfFile { continue }
            var kind = Self.kind(of: token.kind)
            if kind == .joint && !marks.joints[index] { kind = .keyword }
            if kind.opens { braces.append(kind == .openBrace) } else if kind.closes { braces.removeLast() }
            var flags = marks.flags[index]
            // Outside a bracket a statement goes on behind a line break only with `otherwise`.
            if kind == .open || token.kind == .otherwise || kind == .joint && braces.last == false { flags.insert(.breaks) }
            if token.kind == .otherwise {
                flags.insert(.arm)
            } else if breaks > 0 && bytes[token.start] == 58 && token.start + 1 < bytes.count && GesNames.lower(bytes[token.start + 1]), let last = tokens.last, last.kind == .word || last.kind == .close {
                flags.insert(.arm)
            }
            add(marks.signs[index] ? .prefix : kind, token.start, token.end, flags)
        }
    }

    // What the nodes of a script say about its tokens.
    private struct Marks {
        let tree: GesSyntaxTree
        var flags: [GesLayoutFlags]
        // Signs in front of an operand, and words that join two.
        var signs: [Bool]
        var joints: [Bool]
        // The number of tokens before each one without those for line breaks.
        let counts: [Int]

        init(_ tree: GesSyntaxTree) {
            self.tree = tree
            flags = Array(repeating: [], count: tree.tokens.count)
            signs = Array(repeating: false, count: tree.tokens.count)
            joints = signs
            var counts = [0]
            counts.reserveCapacity(tree.tokens.count + 1)
            for token in tree.tokens { counts.append(counts[counts.count - 1] + (token.kind == .newLine ? 0 : 1)) }
            self.counts = counts
        }

        mutating func mark(_ node: GesSyntaxNode, _ shape: inout [Part]) {
            shape.append(Part(kind: .node(node.kind), start: counts[node.firstToken], count: counts[node.endToken]))
            var isOpen = node.kind == .compilationUnit
            var index = node.firstToken
            for child in node.children {
                markOwn(node, index..<child.firstToken, &isOpen)
                if isOpen {
                    var first = child.firstToken
                    while first < child.endToken && tree.tokens[first].kind == .newLine { first += 1 }
                    flags[first].insert(.item)
                }
                mark(child, &shape)
                index = child.endToken
            }
            markOwn(node, index..<node.endToken, &isOpen)
        }

        private mutating func markOwn(_ node: GesSyntaxNode, _ range: Range<Int>, _ isOpen: inout Bool) {
            for index in range {
                let kind = tree.tokens[index].kind
                if node.kind == .assemblyBlock { flags[index].formUnion(isOpen && tree.tokens[index - 1].kind == .newLine ? [.keep, .item] : .keep) }
                if kind == .leftBrace { isOpen = true }
                if node.kind == .binaryExpression || node.kind == .guardedChoiceExpression || node.kind == .choiceBranch {
                    joints[index] = true
                } else if kind == .operatorMinus || kind == .operatorPlus {
                    signs[index] = true
                }
            }
        }
    }

    private static func kind(of kind: GesTokenKind) -> GesLayoutKind {
        switch kind {
        case .else: return .else
        // One that joins no expression, as in `between 1 and 5`, is a mere word (Marks).
        case .when, .otherwise, .operatorAnd, .operatorOr: return .joint
        case .if, .for, .let, .be, .in, .notIn, .is, .as, .of, .to, .with, .without, .emit, .publish, .operatorNot, .operatorXor, .matching, .default: return .keyword
        case .operatorImplication, .projectionArrow, .operatorCollectionUnion, .operatorCollectionIntersect, .operatorEqual, .operatorNotEqual, .operatorLess, .operatorGreater, .operatorLessOrEqual,
            .operatorGreaterOrEqual, .operatorPlus, .operatorMinus, .operatorMultiply, .operatorDivide, .operatorIntegerDivide, .operatorModulo, .operatorRemainder, .operatorPower:
            return .operator
        case .dot: return .dot
        case .superscriptInteger: return .suffix
        case .comma, .semicolon: return .comma
        case .colon: return .colon
        case .leftParen, .leftBracket: return .open
        case .rightParen, .rightBracket: return .close
        case .leftBrace: return .openBrace
        case .rightBrace: return .closeBrace
        default: return .word
        }
    }
}
