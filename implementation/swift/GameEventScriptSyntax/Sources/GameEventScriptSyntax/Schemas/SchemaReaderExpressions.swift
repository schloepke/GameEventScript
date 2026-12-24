// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The expressions of computed fields: a subset of GES expressions with their precedence and spellings, so that the same text
// means the same in a script record. A line break may follow an operator, a keyword, a comma or an opening parenthesis or
// bracket, where the expression cannot end.
extension GesSchemaSourceReader {
    private static let maximumExpressionDepth = 32

    /// A guarded choice `value when condition, …, otherwise fallback`, or a single expression.
    mutating func readExpression() throws -> GesSchemaExpressionSyntax {
        expressionNesting += 1
        if expressionNesting > Self.maximumExpressionDepth { throw failure("The expression is nested too deeply.") }
        let offset = position
        let first = try readDefaultLevel()
        skipSpaces()
        if !atWord("when") {
            expressionNesting -= 1
            return first
        }
        var parts = [first]
        while true {
            try expectWord("when")
            skipTrivia()
            parts.append(try readDefaultLevel())
            let end = position
            skipSpaces()
            let comma = consume(44)
            skipTrivia()
            if atWord("otherwise") {
                _ = word()
                skipTrivia()
                parts.append(try readDefaultLevel())
                break
            }
            if !comma {
                position = end
                throw failure("Expected 'otherwise'.")
            }
            parts.append(try readDefaultLevel())
            skipSpaces()
            if !atWord("when") { throw failure("Expected 'when'.") }
        }
        expressionNesting -= 1
        return try node(.choice, offset, parts)
    }

    private mutating func readDefaultLevel() throws -> GesSchemaExpressionSyntax {
        var left = try readBinary(0)
        while true {
            skipSpaces()
            if !atWord("default") { return left }
            _ = word()
            skipTrivia()
            left = try node(.default, left.offset, [left, try readBinary(0)])
        }
    }

    /// The binary levels from `or` down to multiplication; each level reads the next higher one.
    private mutating func readBinary(_ level: Int) throws -> GesSchemaExpressionSyntax {
        if level == 6 { return try readUnary() }
        var left = try readBinary(level + 1)
        while true {
            skipSpaces()
            if level == 3 && atWord("has") {
                _ = word()
                skipSpaces()
                try expectWord("value")
                left = try node(.hasValue, left.offset, [left])
                continue
            }
            guard let found = binaryOperator(level) else { return left }
            skipTrivia()
            left = try checked(GesSchemaExpressionSyntax(.binary, offset: left.offset, binary: found, children: [left, try readBinary(level + 1)]))
        }
    }

    /// Consumes the operator of a level: 0 or, 1 and, 2 equality, 3 relation, 4 addition, 5 multiplication.
    private mutating func binaryOperator(_ level: Int) -> GesSchemaBinaryOperator? {
        switch level {
        case 0 where atWord("or"):
            _ = word()
            return .or
        case 1 where atWord("and"):
            _ = word()
            return .and
        case 2 where at("<>"):
            position += 2
            return .notEqual
        case 2 where at("=") && !at("=>"):
            position += 1
            return .equal
        case 3 where at("<=") || at(">="):
            let lessOrEqual = bytes[position] == 60
            position += 2
            return lessOrEqual ? .lessOrEqual : .greaterOrEqual
        case 3 where (at("<") && !at("<>")) || at(">"):
            let less = bytes[position] == 60
            position += 1
            return less ? .less : .greater
        case 4 where at("+") || (at("-") && !at("->")):
            let add = bytes[position] == 43
            position += 1
            return add ? .add : .subtract
        case 5 where at("*") || (at("/") && !atComment):
            let multiply = bytes[position] == 42
            position += 1
            return multiply ? .multiply : .divide
        default:
            return nil
        }
    }

    private mutating func readUnary() throws -> GesSchemaExpressionSyntax {
        skipSpaces()
        let offset = position
        if consume(45) {
            skipSpaces()
            return try node(.negate, offset, [try readUnary()])
        }
        if atWord("not") {
            _ = word()
            skipSpaces()
            return try node(.not, offset, [try readUnary()])
        }
        let abs = atWord("abs")
        if abs { _ = word() }
        if let function = abs ? "abs" : try readPrefixFunction() {
            skipSpaces()
            if !at("(") {
                let unary = try readUnary()
                return abs ? try node(.abs, offset, [unary]) : try checked(GesSchemaExpressionSyntax(.function, offset: offset, name: function, children: [unary]))
            }
            // A parenthesized operand is the whole operand, as in GES, and the function is then the base of a power.
            position += 1
            skipTrivia()
            let operand = try readExpression()
            skipTrivia()
            try expect(41)
            return try readPower(abs ? try node(.abs, offset, [operand]) : try checked(GesSchemaExpressionSyntax(.function, offset: offset, name: function, children: [operand])))
        }
        return try readPower(try readPostfix())
    }

    private static let prefixFunctions = ["sqrt", "cbrt", "sin", "cos", "tan", "asin", "acos", "atan", "exp", "ln", "floor", "ceil", "truncate", "round", "rad", "deg"]

    /// The unary functions of GES: roots, trigonometry, exponential and logarithm, rounding and angle conversions, written as a
    /// word or as `√` and `∛`. Returns the ASCII spelling, or nil with the position unchanged.
    private mutating func readPrefixFunction() throws -> String? {
        if at("\u{221A}") {
            position += 3
            return "sqrt"
        }
        if at("\u{221B}") {
            position += 3
            return "cbrt"
        }
        for written in Self.prefixFunctions where atWord(written) {
            _ = word()
            if written != "round" { return written }
            skipSpaces()
            try expectWord("half")
            skipSpaces()
            for mode in ["even", "up", "down"] where atWord(mode) {
                _ = word()
                return "round half " + mode
            }
            throw failure("Expected 'even', 'up' or 'down'.")
        }
        return nil
    }

    /// A power `base ^ exponent`, `base²` or `base³` after its base: the exponent of `^` is a unary expression, so powers
    /// associate to the right and `-x ^ 2` negates the power. A base takes at most one power.
    private mutating func readPower(_ value: GesSchemaExpressionSyntax) throws -> GesSchemaExpressionSyntax {
        let end = position
        skipSpaces()
        let offset = position
        if consume(94) {
            skipTrivia()
            return try checked(GesSchemaExpressionSyntax(.binary, offset: value.offset, binary: .power, children: [value, try readUnary()]))
        }
        if at("\u{00B2}") || at("\u{00B3}") {
            let text = bytes[position + 1] == 0xB2 ? "2" : "3"
            position += 2
            var exponent = GesSchemaValueSyntax()
            exponent.value = GesSchemaLiterals.read(text)!.value
            exponent.text = text
            exponent.offset = offset
            let literal = GesSchemaExpressionSyntax(.literal, offset: offset, literal: exponent)
            return try checked(GesSchemaExpressionSyntax(.binary, offset: value.offset, binary: .power, children: [value, literal]))
        }
        position = end
        return value
    }

    /// Member access `record.field`, the meta members `handle.@root`, `.@id` and `.@part`, the list aggregates `list[:sum]`,
    /// `list[:sum item => value]` and `list[:count]`, the selectors with a condition `list[:count item where condition]`,
    /// `[:any …]` and `[:all …]`, and the projection `list[:select item => value]`.
    private mutating func readPostfix() throws -> GesSchemaExpressionSyntax {
        var value = try readPrimary()
        while true {
            if at("."), position + 1 < bytes.count, GesNames.lower(bytes[position + 1]) || bytes[position + 1] == 96 {
                position += 1
                let offset = position
                let member = at("`") ? try readQuotedName() : try name(GesNames.plain, "field name")
                value = try checked(GesSchemaExpressionSyntax(.member, offset: offset, name: member, children: [value]))
                continue
            }
            if at(".@"), position + 2 < bytes.count, GesNames.lower(bytes[position + 2]) {
                position += 2
                let offset = position
                let meta = try name(GesNames.plain, "meta member name")
                value = try checked(GesSchemaExpressionSyntax(.meta, offset: offset, name: meta, children: [value]))
                continue
            }
            if !at("[") { return value }
            let start = position
            position += 1
            skipTrivia()
            try expect(58)
            let selector = word()
            skipTrivia()
            if selector == "count" && consume(93) {
                value = try node(.count, start, [value])
                continue
            }
            if selector == "filter" {
                let message = "A computed expression has no :filter. Count the elements with [:count item where condition], or test them with [:any item where condition] or [:all item where condition]."
                throw Failure(offset: start, message: message)
            }
            let kinds: [String: GesSchemaExpressionKind] = ["sum": .sum, "count": .count, "any": .any, "all": .all, "select": .select]
            guard let kind = kinds[selector] else {
                throw Failure(offset: start, message: "A computed expression takes the list selectors :sum, :count, :any, :all and :select.")
            }
            if selector == "sum" && consume(93) {
                value = try node(.sum, start, [value])
                continue
            }
            let variable = try name(GesNames.plain, "variable name")
            skipSpaces()
            if kind == .sum || kind == .select {
                if !at("=>") { throw failure("Expected '=>'.") }
                position += 2
            } else {
                try expectWord("where")
            }
            skipTrivia()
            let projection = try readExpression()
            skipTrivia()
            try expect(93)
            value = try checked(GesSchemaExpressionSyntax(kind, offset: start, name: variable, children: [value, projection]))
        }
    }

    private mutating func readPrimary() throws -> GesSchemaExpressionSyntax {
        skipSpaces()
        let offset = position
        if position >= bytes.count { throw failure("Expected an expression.") }
        if consume(40) {
            skipTrivia()
            let inner = try readExpression()
            skipTrivia()
            try expect(41)
            return inner
        }
        if at(":") && position + 1 < bytes.count && GesNames.upper(bytes[position + 1]) { return try readConstruct() }
        if consume(91) {
            skipTrivia()
            var items: [GesSchemaExpressionSyntax] = []
            if !consume(93) {
                while true {
                    items.append(try readExpression())
                    skipTrivia()
                    if consume(93) { break }
                    try expect(44)
                    skipTrivia()
                }
            }
            if items.isEmpty {
                throw Failure(offset: offset, message: "A list in a computed expression holds at least one item.", code: GesSchemaDiagnostic.invalidExpression)
            }
            return try node(.list, offset, items)
        }
        if consume(36) { return GesSchemaExpressionSyntax(.constant, offset: offset, name: try name(GesNames.plain, "constant name")) }
        if consume(35) { return GesSchemaExpressionSyntax(.tag, offset: offset, name: try name(GesNames.plain, "tag name")) }
        for written in ["true", "false"] where atWord(written) {
            _ = word()
            return GesSchemaExpressionSyntax(.boolean, offset: offset, boolean: written == "true")
        }
        if atWord("min") || atWord("max") {
            let kind: GesSchemaExpressionKind = word() == "min" ? .min : .max
            skipSpaces()
            try expectWord("of")
            skipTrivia()
            var arguments = [try readBinary(4)]
            while true {
                skipSpaces()
                if !atWord("and") { break }
                _ = word()
                skipTrivia()
                arguments.append(try readBinary(4))
            }
            if arguments.count < 2 { throw Failure(offset: offset, message: "min of and max of take at least two values joined by and.") }
            return try node(kind, offset, arguments)
        }
        if atWord("clamp") {
            _ = word()
            skipSpaces()
            let value = try readBinary(4)
            skipSpaces()
            try expectWord("between")
            skipTrivia()
            let lower = try readBinary(4)
            skipSpaces()
            try expectWord("and")
            skipTrivia()
            return try node(.clamp, offset, [value, lower, try readBinary(4)])
        }
        if atWord("atan2") || atWord("hypot") {
            let function = word()
            skipSpaces()
            try expect(40)
            skipTrivia()
            var arguments = [try readExpression()]
            skipTrivia()
            while consume(44) {
                skipTrivia()
                arguments.append(try readExpression())
                skipTrivia()
            }
            try expect(41)
            if function == "atan2" ? arguments.count != 2 : arguments.count != 2 && arguments.count != 3 {
                throw Failure(
                    offset: offset,
                    message: function == "atan2" ? "atan2 takes two arguments: atan2(y, x)." : "hypot takes two or three arguments.",
                    code: GesSchemaDiagnostic.invalidExpression
                )
            }
            return try checked(GesSchemaExpressionSyntax(.function, offset: offset, name: function, children: arguments))
        }
        // `self` and `party.name` read the entry and the party of a visibility rule; a field of either name is written in
        // backticks.
        if atWord("self") {
            _ = word()
            return GesSchemaExpressionSyntax(.`self`, offset: offset)
        }
        if atWord("party") {
            _ = word()
            if !at(".") || position + 1 >= bytes.count || !(GesNames.lower(bytes[position + 1]) || bytes[position + 1] == 96) {
                throw Failure(
                    offset: offset,
                    message: "party reads a party value as party.name; a field named party is written `party`.",
                    code: GesSchemaDiagnostic.invalidExpression
                )
            }
            position += 1
            let party = at("`") ? try readQuotedName() : try name(GesNames.plain, "party value name")
            return GesSchemaExpressionSyntax(.party, offset: offset, name: party)
        }
        if at("`") { return GesSchemaExpressionSyntax(.name, offset: offset, name: try readQuotedName()) }
        if GesNames.lower(bytes[position]) {
            let written = try name(GesNames.plain, "name")
            if !Self.isPlainName(written) {
                throw Failure(
                    offset: offset,
                    message: "'\(written)' is a GES keyword or constant; a computed expression names a field or let '\(written)' in backticks, as `\(written)`.",
                    code: GesSchemaDiagnostic.invalidExpression
                )
            }
            return GesSchemaExpressionSyntax(.name, offset: offset, name: written)
        }
        if bytes[position] >= 48 && bytes[position] <= 57 { return GesSchemaExpressionSyntax(.literal, offset: offset, literal: try readExpressionLiteral()) }
        throw failure("Expected an expression.")
    }

    /// A number with its suffix. Besides the ends of other literals it stops at an operator; a minus continues only an exponent.
    /// A power sign, a `*` or a parenthesized part continues the literal only where it belongs to its unit, as in `16m²`,
    /// `5N*m` or `3J/(kg·K)`; otherwise, as in `2²` or `2s²`, the longest literal before it is the base of a power.
    private mutating func readExpressionLiteral() throws -> GesSchemaValueSyntax {
        let offset = position
        var end = literalEnd(from: offset, expression: true)
        var found = GesSchemaLiterals.read(bytes, offset, end)
        var cut = end - 1
        while found == nil && cut > offset {
            // `^` is one byte; `²` and `³` are C2 B2 and C2 B3.
            let power = bytes[cut] == 94 || bytes[cut] == 0xC2 && cut + 1 < end && (bytes[cut + 1] == 0xB2 || bytes[cut + 1] == 0xB3)
            let unitPart = bytes[cut] == 42 || bytes[cut] == 47 && cut + 1 < end && bytes[cut + 1] == 40
            if power || unitPart, let shorter = GesSchemaLiterals.read(bytes, offset, cut) {
                found = shorter
                end = cut
            }
            cut -= 1
        }
        guard let read = found else {
            throw Failure(offset: offset, message: "Expected an exact finite number with a unit known to literals.")
        }
        position = end
        var result = GesSchemaValueSyntax()
        result.value = read.value
        result.unit = read.unit
        result.isPercent = read.isPercent
        result.text = String(decoding: bytes[offset..<end], as: UTF8.self)
        result.offset = offset
        return result
    }

    /// A minus continues only the exponent of a decimal literal; in a hexadecimal literal such as `0x1e - 1`, `e` is a digit.
    func isExpressionLiteralEnd(_ start: Int, _ index: Int) -> Bool {
        let byte = bytes[index]
        if byte == 45 {
            let hexadecimal = bytes[start] == 48 && start + 1 < bytes.count && bytes[start + 1] == 120
            return !(index > 1 && (bytes[index - 1] == 101 || bytes[index - 1] == 69) && bytes[index - 2] >= 48 && bytes[index - 2] <= 57 && !hexadecimal)
        }
        return isLiteralEnd(index) || byte == 91 || byte == 93 || byte == 43 || byte == 42 || byte == 60 || byte == 62 || byte == 61
    }

    /// A spatial value built with the constructor of its type, as in a script: `:Vector(x: 1m, y: 2m)`, `:Point(1m, 2m)`,
    /// `:Box(lower: a, upper: b)`, `:Disc(radius: r)` or `:Poly(points: [a, b, c])`. Each argument is labeled or positional.
    private mutating func readConstruct() throws -> GesSchemaExpressionSyntax {
        let offset = position
        position += 1
        let type = try name({ !$0.isEmpty && GesNames.upper($0.utf8.first!) }, "type name")
        if type != "Vector" && type != "Point" && type != "Box" && type != "Disc" && type != "Poly" {
            throw Failure(
                offset: offset,
                message: "A computed expression constructs :Vector, :Point, :Box, :Disc or :Poly, not :\(type).",
                code: GesSchemaDiagnostic.invalidExpression
            )
        }
        skipSpaces()
        try expect(40)
        skipTrivia()
        var arguments: [GesSchemaExpressionSyntax] = []
        var labels: [String] = []
        if !consume(41) {
            while true {
                let start = position
                var label = ""
                if position < bytes.count && GesNames.lower(bytes[position]) {
                    let written = word()
                    skipSpaces()
                    if consume(58) { label = written } else { position = start }
                }
                skipTrivia()
                arguments.append(try readExpression())
                labels.append(label)
                skipTrivia()
                if consume(41) { break }
                try expect(44)
                skipTrivia()
            }
        }
        return try checked(GesSchemaExpressionSyntax(.construct, offset: offset, name: type, children: arguments, labels: labels))
    }

    /// A name in backticks, which may be a word that GES reserves, such as `length` or `e`: a field or let of that name.
    private mutating func readQuotedName() throws -> String {
        let start = position
        position += 1
        var close = position
        while close < bytes.count && bytes[close] != 96 && bytes[close] != 13 && bytes[close] != 10 { close += 1 }
        let written = String(decoding: bytes[position..<close], as: UTF8.self)
        if close >= bytes.count || bytes[close] != 96 || !GesNames.plain(written) {
            throw Failure(offset: start, message: "Expected a name between two backticks, such as `length`.")
        }
        position = close + 1
        return written
    }

    /// Whether GES reads a name as a plain name, rather than as a keyword or constant that only backticks make a name.
    static func isPlainName(_ written: String) -> Bool {
        let tokens = GesLexer.tokenize(written)
        return !tokens.isEmpty && tokens[0].kind == .identifier && tokens[0].text == written
    }

    private func at(_ text: String) -> Bool {
        var next = position
        for byte in text.utf8 {
            if next >= bytes.count || bytes[next] != byte { return false }
            next += 1
        }
        return true
    }

    private func node(_ kind: GesSchemaExpressionKind, _ offset: Int, _ children: [GesSchemaExpressionSyntax]) throws -> GesSchemaExpressionSyntax {
        try checked(GesSchemaExpressionSyntax(kind, offset: offset, children: children))
    }

    private func checked(_ node: GesSchemaExpressionSyntax) throws -> GesSchemaExpressionSyntax {
        if node.depth > Self.maximumExpressionDepth { throw Failure(offset: node.offset, message: "The expression is nested too deeply.") }
        return node
    }
}
