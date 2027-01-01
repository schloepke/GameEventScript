// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) public struct GesLexer {
    let scalars: [Unicode.Scalar]
    // The source again as bytes when it is ASCII, empty otherwise: with Strings made of them, 262,141 broken imports take a third less time.
    let ascii: [UInt8]
    var index = 0, line = 1, column = 1, byteOffset = 0
    var previousCR = false
    // Open groups: `(` and `[` make line breaks trivia, `{` makes them statement separators again
    // (specs/Language.md#lexical-rules). A closer also ends the unclosed groups inside it, but never one outside the
    // innermost open block, so an unclosed `(` cannot swallow the line breaks after its block.
    var groups: [Unicode.Scalar] = []

    @_spi(Syntax) public init(_ text: String) {
        scalars = Array(text.unicodeScalars)
        ascii = text.utf8.count == scalars.count ? Array(text.utf8) : []
    }

    /// Every token of a source, ending with endOfFile; together they reproduce the source exactly.
    @_spi(Syntax) public static func tokenize(_ text: String) -> [GesToken] {
        var lexer = GesLexer(text)
        var tokens: [GesToken] = []
        repeat { tokens.append(lexer.read()) } while tokens[tokens.count - 1].kind != .endOfFile
        return tokens
    }

    @_spi(Syntax) public static func lower(_ c: Unicode.Scalar) -> Bool { (97...122).contains(c.value) }

    @_spi(Syntax) public static func upper(_ c: Unicode.Scalar) -> Bool { (65...90).contains(c.value) }

    @_spi(Syntax) public static func letter(_ c: Unicode.Scalar) -> Bool { lower(c) || upper(c) }

    @_spi(Syntax) public static func digit(_ c: Unicode.Scalar) -> Bool { (48...57).contains(c.value) }

    // Only space, tab and the line breaks LF and CR are portable source whitespace.
    static func space(_ c: Unicode.Scalar) -> Bool { [9, 10, 13, 32].contains(c.value) }

    // A lowercase ASCII letter, then ASCII letters or digits, then optionally `_0` or `_` with digits without a leading zero.
    static func quotableName(_ name: String) -> Bool {
        let scalars = Array(name.unicodeScalars)
        guard let first = scalars.first, lower(first) else { return false }
        var index = 1
        while index < scalars.count && (letter(scalars[index]) || digit(scalars[index])) { index += 1 }
        if index == scalars.count { return true }
        guard scalars[index] == "_", index + 1 < scalars.count else { return false }
        index += 1
        if scalars[index] == "0" { return index + 1 == scalars.count }
        return scalars[index...].allSatisfy { digit($0) }
    }

    static func validSuffix(_ text: String) -> Bool {
        guard let separator = text.firstIndex(of: "_") else { return true }
        let digits = text[text.index(after: separator)...]
        return !digits.isEmpty && (digits.count == 1 || digits.first != "0")
    }

    // Keyword words of the C# lexer; every other lowercase word is an identifier.
    static let keywords: [String: GesTokenKind] = [
        "on": .on,
        "record": .record,
        "predicate": .predicate,
        "function": .function,
        "emit": .emit,
        "publish": .publish,
        "cancel": .cancel,
        "transaction": .transaction,
        "matching": .matching,
        "without": .without,
        "let": .`let`,
        "as": .`as`,
        "be": .be,
        "when": .when,
        "otherwise": .otherwise,
        "has": .has,
        "parse": .keywordParse,
        "empty": .empty,
        "if": .`if`,
        "else": .`else`,
        "for": .`for`,
        "in": .`in`,
        "of": .of,
        "starts": .starts,
        "ends": .ends,
        "with": .with,
        "is": .`is`,
        "numeric": .numeric,
        "or": .operatorOr,
        "xor": .operatorXor,
        "and": .operatorAnd,
        "div": .operatorIntegerDivide,
        "mod": .operatorModulo,
        "rem": .operatorRemainder,
        "not": .operatorNot,
        "to": .to,
        "true": .`true`,
        "false": .`false`,
        "nothing": .nothing,
        "pi": .mathConstantPi,
        "e": .mathConstantE,
        "tau": .mathConstantTau,
        "infinity": .mathConstantInfinity,
        "abs": .intrinsicAbs,
        "ln": .intrinsicLn,
        "exp": .intrinsicExp,
        "sqrt": .intrinsicSqrt,
        "cbrt": .intrinsicCbrt,
        "chance": .intrinsicChance,
        "floor": .intrinsicFloor,
        "ceil": .intrinsicCeil,
        "truncate": .intrinsicTruncate,
        "rad": .intrinsicRad,
        "deg": .intrinsicDeg,
        "wrap": .intrinsicWrap,
        "round": .intrinsicRound,
        "sin": .intrinsicSin,
        "cos": .intrinsicCos,
        "tan": .intrinsicTan,
        "asin": .intrinsicAsin,
        "acos": .intrinsicAcos,
        "atan": .intrinsicAtan,
        "atan2": .intrinsicAtan2,
        "hypot": .intrinsicHypot,
        "distance": .intrinsicDistance,
        "squared": .intrinsicSquared,
        "length": .intrinsicLength,
        "normalize": .intrinsicNormalize,
        "dot": .intrinsicDot,
        "cross": .intrinsicCross,
        "angle": .intrinsicAngle,
        "random": .keywordRandom,
        "series": .series,
        "fibonacci": .fibonacci,
        "factorial": .factorial,
        "clamp": .clamp,
        "min": .min,
        "max": .max,
        "zip": .zip,
        "roll": .roll,
        "default": .`default`,
        "module": .module,
        "constant": .constant,
    ]

    // Selector keywords; another `:word` is a selector name.
    static let selectors: [String: GesTokenKind] = [
        ":any": .selectorAny,
        ":all": .selectorAll,
        ":filter": .selectorFilter,
        ":has": .selectorHas,
        ":take": .selectorTake,
        ":drop": .selectorDrop,
        ":count": .selectorCount,
        ":choose": .selectorChoose,
        ":draw": .selectorDraw,
        ":shuffle": .selectorShuffle,
        ":reverse": .selectorReverse,
        ":sum": .selectorSum,
        ":average": .selectorAverage,
        ":select": .selectorSelect,
        ":contains": .selectorContains,
        ":sort": .selectorSort,
    ]

    static let pairs: [String: GesTokenKind] = ["<>": .operatorNotEqual, "<=": .operatorLessOrEqual, ">=": .operatorGreaterOrEqual, "->": .operatorImplication, "=>": .projectionArrow]

    // Punctuation and operator characters with the C# kind and the spelling the parser and lowering read.
    static let characters: [Unicode.Scalar: (GesTokenKind, String)] = [
        "(": (.leftParen, "("), ")": (.rightParen, ")"), "{": (.leftBrace, "{"), "}": (.rightBrace, "}"), "[": (.leftBracket, "["), "]": (.rightBracket, "]"),
        ",": (.comma, ","), ";": (.semicolon, ";"), ".": (.dot, "."), ":": (.colon, ":"), "_": (.underscore, "_"),
        "=": (.operatorEqual, "="), "<": (.operatorLess, "<"), ">": (.operatorGreater, ">"), "|": (.operatorCollectionUnion, "|"), "^": (.operatorPower, "^"),
        "&": (.operatorCollectionIntersect, "&"), "+": (.operatorPlus, "+"), "-": (.operatorMinus, "-"), "*": (.operatorMultiply, "*"), "/": (.operatorDivide, "/"), "!": (.operatorNot, "!"),
        "·": (.operatorMultiply, "*"), "×": (.operatorMultiply, "*"), "⋅": (.operatorMultiply, "*"), "÷": (.operatorDivide, "/"), "−": (.operatorMinus, "-"),
        "∞": (.mathConstantInfinity, "infinity"), "π": (.mathConstantPi, "pi"), "∏": (.mathConstantPi, "pi"), "ℇ": (.mathConstantE, "e"), "τ": (.mathConstantTau, "tau"),
        "√": (.intrinsicSqrt, "sqrt"), "∛": (.intrinsicCbrt, "cbrt"), "°": (.identifier, "degree"), "Ω": (.identifier, "ohm"), "\u{2126}": (.identifier, "ohm"), "∧": (.operatorAnd, "and"), "∨": (.operatorOr, "or"),
        "∈": (.in, "in"), "∉": (.notIn, "not in"), "⊕": (.operatorXor, "xor"), "≤": (.operatorLessOrEqual, "<="), "≥": (.operatorGreaterOrEqual, ">="),
        "¬": (.operatorNot, "!"), "~": (.operatorNot, "!"), "≠": (.operatorNotEqual, "<>"), "→": (.operatorImplication, "->"), "⇒": (.operatorImplication, "->"), "↦": (.projectionArrow, "=>"),
        "²": (.superscriptInteger, "2"), "³": (.superscriptInteger, "3"),
    ]

    static let unitStarts = GesQuantityUnit.suffixStarts
    static let boundaries = Set("(){}[],;.:#+-*/!~&|^=<>·×÷−∞∏ℇτφ√∛°Ω\u{2126}∧∨∈∉⊕⋅≤≥¬≠≈≅→⇒↦²³".unicodeScalars)
    var current: Unicode.Scalar { peek(0) }

    func peek(_ offset: Int = 1) -> Unicode.Scalar { index + offset < scalars.count ? scalars[index + offset] : "\0" }

    /// The scalar index after a handle type's projection `(:Name)` at the current position, or the current index when none follows.
    func handleProjectionEnd() -> Int {
        if index + 3 >= scalars.count || current != "(" || peek() != ":" || !Self.upper(peek(2)) { return index }
        var end = index + 3
        while end < scalars.count && (Self.letter(scalars[end]) || Self.digit(scalars[end])) { end += 1 }
        while end + 1 < scalars.count && scalars[end] == "_" && Self.upper(scalars[end + 1]) {
            end += 2
            while end < scalars.count && (Self.letter(scalars[end]) || Self.digit(scalars[end])) { end += 1 }
        }
        return end < scalars.count && scalars[end] == ")" ? end + 1 : index
    }

    mutating func advance() {
        guard index < scalars.count else { return }
        let c = current
        byteOffset += String(c).utf8.count
        if c == "\r" {
            line += 1
            column = 1
            previousCR = true
        } else if c == "\n" {
            if !previousCR { line += 1 }
            column = 1
            previousCR = false
        } else {
            column += 1
            previousCR = false
        }
        index += 1
    }

    func slice(_ start: Int) -> String { ascii.isEmpty ? String(String.UnicodeScalarView(scalars[start..<index])) : String(decoding: ascii[start..<index], as: UTF8.self) }

    var inGroup: Bool { groups.last.map { $0 != "{" } ?? false }

    @_spi(Syntax) public mutating func read() -> GesToken {
        let token = readToken()
        switch token.kind {
        case .leftParen: groups.append("(")
        case .leftBracket: groups.append("[")
        case .leftBrace: groups.append("{")
        case .rightParen: close("(")
        case .rightBracket: close("[")
        case .rightBrace: close("{")
        default: break
        }
        return token
    }

    private mutating func close(_ opener: Unicode.Scalar) {
        for index in groups.indices.reversed() {
            if groups[index] == opener {
                groups.removeSubrange(index...)
                return
            }
            if groups[index] == "{" { return }
        }
    }

    private mutating func readToken() -> GesToken {
        // Each read starts where the previous token ended, so everything skipped here is leading trivia.
        let fullStart = byteOffset
        // A leading BOM is trivia of the first token and occupies no column.
        if index == 0 && current == "\u{FEFF}" {
            index = 1
            byteOffset = 3
        }
        while index < scalars.count {
            if current == " " || current == "\t" {
                advance()
                continue
            }
            if current == "/" && peek() == "/" {
                while index < scalars.count && current != "\n" && current != "\r" { advance() }
                continue
            }
            // Inside parentheses and brackets a line break separates nothing and is leading trivia.
            if (current == "\r" || current == "\n") && inGroup {
                let cr = current == "\r"
                advance()
                if cr && current == "\n" { advance() }
                continue
            }
            break
        }
        let start = index
        let firstLine = line
        let firstColumn = column
        let startByte = byteOffset

        func token(_ kind: GesTokenKind, _ text: String, word: Bool = false) -> GesToken {
            .init(kind: kind, text: text, isWord: word, line: firstLine, column: firstColumn, endLine: line, endColumn: column, fullStart: fullStart, start: startByte, end: byteOffset)
        }

        if index == scalars.count { return token(.endOfFile, "") }
        if current == "\r" || current == "\n" {
            let cr = current == "\r"
            advance()
            if cr && current == "\n" { advance() }
            return token(.newLine, "\n")
        }
        let first = current
        // A handle type `@Name`, with an attached `~` for a handle type with a version.
        if first == "@" && Self.upper(peek()) {
            advance()
            while Self.letter(current) || Self.digit(current) { advance() }
            while current == "_" && Self.upper(peek()) {
                advance()
                while Self.letter(current) || Self.digit(current) { advance() }
            }
            let projectionEnd = handleProjectionEnd()
            while index < projectionEnd { advance() }
            if current == "~" { advance() }
            let attachedIllegal = current == "&" && peek() == "&" || current == "|" && peek() == "|" || current == "^" && ["&", "|", "^"].contains(peek())
            if attachedIllegal || (index < scalars.count && !Self.space(current) && !Self.boundaries.contains(current)) {
                while index < scalars.count && !Self.space(current) { advance() }
                return token(.illegal, slice(start))
            }
            return token(.handleTypeName, slice(start))
        }
        // `@word`: a handle meta member such as `@id`; the word reads like an identifier.
        if first == "@" && Self.lower(peek()) {
            advance()
            while Self.letter(current) || Self.digit(current) { advance() }
            let attachedIllegal = current == "&" && peek() == "&" || current == "|" && peek() == "|" || current == "^" && ["&", "|", "^"].contains(peek())
            if attachedIllegal || (index < scalars.count && !Self.space(current) && !Self.boundaries.contains(current)) {
                while index < scalars.count && !Self.space(current) { advance() }
                return token(.illegal, slice(start))
            }
            return token(.handleMetaName, slice(start))
        }
        if Self.letter(first) || ((first == ":" || first == "#" || first == "$") && Self.letter(peek())) {
            if !Self.letter(first) {
                if (first == "#" || first == "$") && !Self.lower(peek()) {
                    advance()
                    return token(.illegal, slice(start))
                }
                advance()
            }
            while Self.letter(current) || Self.digit(current) { advance() }
            if Self.upper(first) || (first == ":" && Self.upper(scalars[start + 1])) {
                while current == "_" && Self.upper(peek()) {
                    advance()
                    while Self.letter(current) || Self.digit(current) { advance() }
                }
            }
            if Self.lower(first) && current == "_" {
                advance()
                while Self.digit(current) { advance() }
            }
            let attachedIllegal = current == "&" && peek() == "&" || current == "|" && peek() == "|" || current == "^" && ["&", "|", "^"].contains(peek())
            if !Self.validSuffix(slice(start)) || attachedIllegal || (index < scalars.count && !Self.space(current) && !Self.boundaries.contains(current)) {
                while index < scalars.count && !Self.space(current) { advance() }
                return token(.illegal, slice(start))
            }
            let text = slice(start)
            if first == "#" { return token(.tag, text) }
            if first == "$" { return token(.constantReference, text) }
            if first == ":" { return token(Self.upper(scalars[start + 1]) ? .typeName : Self.selectors[text] ?? .selector, text) }
            if Self.upper(first) { return token(.message, text) }
            return token(Self.keywords[text] ?? .identifier, text, word: true)
        }
        // A hexadecimal integer such as `0xff_88_00` is a number token without unit or percentage; missing digits, other
        // attached characters and values above Int64.max make the whole word illegal.
        if first == "0" && peek() == "x" {
            advance()
            advance()
            while GesNumberLiteral.hexDigit(current) != nil || current == "_" && GesNumberLiteral.hexDigit(peek()) != nil { advance() }
            let text = slice(start)
            if index == scalars.count || Self.space(current) || Self.boundaries.contains(current), GesNumberLiteral.read(text).isValid { return token(.float, text) }
            while index < scalars.count && !Self.space(current) { advance() }
            return token(.illegal, slice(start))
        }
        if Self.digit(first) {
            while Self.digit(current) || current == "_" && Self.digit(peek()) { advance() }
            if current == "." && Self.digit(peek()) {
                advance()
                while Self.digit(current) || current == "_" && Self.digit(peek()) { advance() }
            }
            // The longest unit spelling directly followed by a boundary forms one quantity literal, so `10m/s` is a speed
            // and `10m / s` a division. The token text keeps the spelling, whose decoding applies prefix scaling.
            var quantity = false
            // Only these characters start a unit spelling, so unitless numbers skip the table.
            let suffixLength = Self.unitStarts.contains(current) ? GesQuantityUnit.suffixLength(scalars, at: index) { Self.space($0) || Self.boundaries.contains($0) } : 0
            if current == "%" {
                advance()
                // As in C#, a percentage ends at whitespace, a structural boundary or a dice `d`+digit, not at a letter.
                if index < scalars.count && !Self.space(current) && !Self.boundaries.contains(current) && !(current == "d" && Self.digit(peek())) {
                    while index < scalars.count && !Self.space(current) { advance() }
                    return token(.illegal, slice(start))
                }
            } else if suffixLength > 0 {
                for _ in 0..<suffixLength { advance() }
                quantity = true
            } else if current == "K" || current == "k", let ambiguous = GesQuantityUnit.ambiguousSpelling(scalars, at: index, end: scalars.count),
                index + ambiguous.unicodeScalars.count == scalars.count || Self.space(scalars[index + ambiguous.unicodeScalars.count])
                    || Self.boundaries.contains(scalars[index + ambiguous.unicodeScalars.count])
            {
                // An ambiguous data spelling such as `5KB` is one illegal word, which the parser reports with its hint.
                for _ in 0..<ambiguous.unicodeScalars.count { advance() }
                return token(.illegal, slice(start))
            } else if current == "°" {
                // `°` not followed by a boundary is no degree suffix, and the whole word is illegal.
                while index < scalars.count && !Self.space(current) { advance() }
                return token(.illegal, slice(start))
            }
            if index < scalars.count && !Self.letter(current) && !Self.space(current) && !Self.boundaries.contains(current) {
                while index < scalars.count && !Self.space(current) { advance() }
                return token(.illegal, slice(start))
            }
            let text = slice(start)
            return token(quantity ? .unitNumber : text.unicodeScalars.last == "%" ? .percentage : .float, text)
        }
        // A name in backticks, such as `length` in backticks, is an identifier whose value is the inner name: a lower name,
        // which may be any keyword word, optionally with a binding's derivation suffix (specs/Language.md#lexical-rules).
        // Other content up to the closing backtick on the same line is one illegal token; an unclosed backtick alone is one.
        if first == "`" {
            var close = index + 1
            while close < scalars.count && scalars[close] != "`" && scalars[close] != "\r" && scalars[close] != "\n" { close += 1 }
            guard close < scalars.count && scalars[close] == "`" else {
                advance()
                return token(.illegal, "`")
            }
            while index <= close { advance() }
            let name = String(String.UnicodeScalarView(scalars[(start + 1)..<close]))
            return Self.quotableName(name) ? token(.identifier, name, word: true) : token(.illegal, slice(start))
        }
        if first == "\"" || first == "'" {
            // Only a doubled delimiter escapes the quote; a backslash is ordinary text.
            var end = index
            let value = GesTextLiteralReader.read(scalars, &end)
            while index < end { advance() }
            return value.map { token(.text, $0) } ?? token(.illegal, slice(start))
        }
        let pair = String(first) + String(peek())
        if let kind = Self.pairs[pair] {
            advance()
            advance()
            return token(kind, pair)
        }
        advance()
        if let (kind, text) = Self.characters[first] { return token(kind, text) }
        return token(.illegal, String(first))
    }
}
