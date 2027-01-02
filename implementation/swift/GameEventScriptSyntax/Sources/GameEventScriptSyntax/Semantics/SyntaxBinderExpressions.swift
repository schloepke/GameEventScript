// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesSyntaxBinder {
    // Every expression is one element: a child node, or a single token for a literal or a name.
    func expression(_ c: inout Cursor) throws -> GesExpression {
        try c.newlines()
        if c.node != nil { return try bindExpression(c.takeNode()) }
        return try primary(&c)
    }

    func primary(_ c: inout Cursor) throws -> GesExpression { try primary(c.advance()) }

    func primary(_ token: GesToken) throws -> GesExpression {
        if token.isNumber {
            guard let value = GesConstantFolding.number(GesNumberLiteral.read(token.text, percentage: token.text.hasSuffix("%"), allowGrouping: false)) else { throw Mismatch(token: 0) }
            let result = node(.literal(value), token, token)
            result.decimalLiteral = token.text.contains(".") || value.kind == .float
            return result
        }
        switch token.kind {
        case .text: return node(.literal(.text(token.text)), token, token)
        case .tag: return node(.literal(.tag(String(token.text.dropFirst()))), token, token)
        case .constantReference: return node(.constant(String(token.text.dropFirst())), token, token)
        case .`true`: return node(.literal(.boolean(true)), token, token)
        case .`false`: return node(.literal(.boolean(false)), token, token)
        case .nothing: return node(.literal(.nothing), token, token)
        case .identifier: return node(.name(token.text), token, token)
        default:
            guard let constant = Self.mathConstants[token.kind] else { throw Mismatch(token: 0) }
            // A math constant is a binary64 literal, so as a random bound it draws continuously, as in C#.
            let result = node(.literal(.float(constant)), token, token)
            result.decimalLiteral = true
            return result
        }
    }

    func bindExpression(_ node: GesSyntaxNode) throws -> GesExpression {
        switch node.kind {
        case .guardedChoiceExpression: return try guardedChoice(node)
        case .binaryExpression: return try binary(node)
        case .membershipExpression: return try membership(node)
        case .typeOperationExpression: return try typeOperation(node)
        case .unaryExpression: return try unary(node)
        case .failExpression: return try failure(node)
        case .intrinsicCallExpression: return try intrinsicCall(node)
        case .clampExpression: return try clamp(node)
        case .variadicExpression: return try variadic(node)
        case .extensionCallExpression: return try extensionCall(node)
        case .memberAccessExpression: return try memberAccess(node)
        case .collectionAccessExpression: return try collectionAccess(node)
        case .typeConstructorExpression: return try typeConstructor(node)
        case .diceLiteralExpression, .bytesLiteralExpression: return try diceLiteral(node)
        case .collectionFactoryExpression: return try collectionFactory(node)
        case .rangeExpression: return try rangeNode(node)
        case .randomExpression: return try random(node)
        case .seededRandomExpression: return try seededRandom(node)
        case .seriesExpression: return try series(node)
        case .diceExpression: return try dice(node)
        case .listLiteralExpression, .mapLiteralExpression: return try collection(node)
        case .messageExpression: return try messageLiteral(node)
        case .callExpression: return try call(node)
        case .handlerLiteralExpression: return try handlerLiteral(node)
        case .parenthesizedExpression: return try parenthesized(node)
        case .storeExpression: return try store(node)
        case .cancelExpression: return try cancel(node)
        case .subscribeExpression: return try subscribe(node)
        case .sendExpression: return try send(node)
        default: throw Mismatch(token: node.firstToken)
        }
    }

    func rangeNode(_ node: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(node)
        let start = try c.expect(.identifier)
        return try rangeExpression(&c, start)
    }

    func send(_ node: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(node)
        let start = try c.advance()
        return try sendBody(&c, publish: start.kind == .publish, start: start)
    }

    func guardedChoice(_ choice: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(choice)
        var branches: [(GesExpression, GesExpression)] = []
        if c.is(.when) {
            let start = try c.advance()
            while true {
                try c.newlines()
                var b = cursor(try c.takeNode(.choiceBranch))
                let condition = try expression(&b)
                try b.newlines()
                try b.expectWord("then")
                branches.append((try expression(&b), condition))
                if !(try c.match(.comma)) { break }
                try c.newlines()
                if c.is(.otherwise) { break }
                _ = try c.match(.operatorOr)
                try c.newlines()
                try c.expect(.when)
            }
            try c.newlines()
            try c.expect(.otherwise)
            let fallback = try expression(&c)
            return .init(.choice(branches, fallback), location(start, c.previous))
        }
        var b = cursor(try c.takeNode(.choiceBranch))
        let first = try expression(&b)
        try b.expect(.when)
        branches.append((first, try expression(&b)))
        while try c.match(.comma) {
            try c.newlines()
            if c.is(.otherwise) { break }
            _ = try c.match(.operatorOr)
            try c.newlines()
            var next = cursor(try c.takeNode(.choiceBranch))
            let value = try expression(&next)
            try next.newlines()
            try next.expect(.when)
            branches.append((value, try expression(&next)))
        }
        try c.newlines()
        try c.expect(.otherwise)
        let fallback = try expression(&c)
        return combined(.choice(branches, fallback), first, fallback, c.previous)
    }

    func binary(_ binary: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(binary)
        let left = try expression(&c)
        if c.is(.superscriptInteger) {
            let token = try c.advance()
            let exponent = node(.literal(.integer(Int64(token.text)!)), token, token)
            return combined(.binary(.power, left, exponent), left, exponent, c.previous)
        }
        // Implicit multiplication, such as `2pi`, has no operator token.
        guard c.isOwnToken, let operation = GesBinaryOperator(c.current.kind) else {
            let right = try expression(&c)
            return combined(.binary(.multiply, left, right), left, right, c.previous)
        }
        try c.advance()
        try c.newlines()
        let right = try expression(&c)
        return combined(.binary(operation, left, right), left, right, c.previous)
    }

    func membership(_ membership: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(membership)
        let left = try expression(&c)
        let op = try c.advance().kind
        try c.newlines()
        var operation = GesBinaryOperator.contains
        switch op {
        case .has:
            try c.expectWord("value")
            return ranged(.unary(.hasValue, left), left)
        case .starts, .ends:
            try c.expect(.with)
            operation = op == .starts ? .startsWith : .endsWith
            try c.newlines()
        case .in where c.isWord("values") && c.peekSignificant(1).kind == .of:
            try c.advance()
            try c.newlines()
            try c.expect(.of)
            operation = .containsValue
        default: break
        }
        let right = try expression(&c)
        let result = combined(.binary(operation, left, right), left, right, c.previous)
        return op == .notIn ? ranged(.unary(.not, result), result) : result
    }

    func typeOperation(_ operation: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(operation)
        if c.is(.is) {
            // `is name` without a subject tests the handler's message.
            let start = try c.advance()
            try c.newlines()
            let negated = try c.match(.operatorNot)
            try c.newlines()
            let name = try c.identifier()
            notes?.call(GesRoutine.testTarget(name, hasSubject: false))
            let value = node(.predicate(nil, name), start, c.previous)
            return negated ? node(.unary(.not, value), start, c.previous) : value
        }
        let subject = try expression(&c)
        let op = try c.advance().kind
        try c.newlines()
        if op == .as { return ranged(.cast(subject, try calledType(c.takeNode(.typeReference))), subject) }
        let negated = try c.match(.operatorNot)
        try c.newlines()
        let value = try isTest(&c, subject)
        return negated ? ranged(.unary(.not, value), value) : value
    }

    func isTest(_ c: inout Cursor, _ input: GesExpression) throws -> GesExpression {
        if c.isNode(.typeReference) { return ranged(.check(input, try typeName(c.takeNode())), input) }
        if c.is(.numeric) || c.is(.nothing) || c.isWord("integer") || c.isWord("fractional") { return ranged(.check(input, try c.advance().text), input) }
        if try c.match(.empty) { return ranged(.unary(.empty, input), input) }
        if try c.matchWord("failure") { return ranged(.unary(.isFailure, input), input) }
        if c.isOwnToken && c.current.kind.isSelector && c.peekSignificant(1).kind == .dot {
            let (ns, function) = try extensionSymbol(&c)
            // The call ranges from the subject to the function name.
            let call = combined(.extensionCall(ns, function, [.init(label: "_", value: input)]), input, nil, c.previous)
            notes?.call(call)
            return ranged(.unary(.predicate, call), call)
        }
        if try c.matchWord("between") {
            try c.newlines()
            let minimum = try expression(&c)
            try c.newlines()
            try c.expect(.operatorAnd)
            try c.newlines()
            let maximum = try expression(&c)
            return combined(.between(input, minimum, maximum), input, maximum, c.previous)
        }
        if try c.matchWord("at") {
            try c.newlines()
            let op: GesBinaryOperator = try c.advance().text == "least" ? .greaterOrEqual : .lessOrEqual
            let right = try expression(&c)
            return combined(.binary(op, input, right), input, right, c.previous)
        }
        if c.isWord("less") || c.isWord("more") {
            let op: GesBinaryOperator = try c.advance().text == "less" ? .less : .greater
            try c.newlines()
            try c.expectWord("than")
            let right = try expression(&c)
            return combined(.binary(op, input, right), input, right, c.previous)
        }
        if c.is(.identifier) {
            let name = try c.advance().text
            notes?.call(GesRoutine.testTarget(name, hasSubject: true))
            return ranged(.predicate(input, name), input)
        }
        if c.is(.message) {
            // `is Hit` is the empty signature, as `on Ready` is `on Ready()`.
            let message = try c.advance().text
            var labels: [String] = []
            if try c.match(.leftParen) {
                try c.newlines()
                if !c.is(.rightParen) {
                    repeat {
                        try c.newlines()
                        labels.append(try c.match(.underscore) ? "_" : try c.identifier())
                        try c.newlines()
                    } while try c.match(.comma)
                }
                try c.expect(.rightParen)
            }
            let test = ranged(.signatureCheck(input, message, labels), input)
            notes?.test(test, combined(test.kind, input, nil, c.previous).location)
            return test
        }
        // `is value`, optionally followed by `or less` or `or more`.
        let right = try expression(&c)
        try c.newlines()
        var op = GesBinaryOperator.equal
        if try c.match(.operatorOr) {
            try c.newlines()
            op = try c.matchWord("less") ? .lessOrEqual : .greaterOrEqual
            if op == .greaterOrEqual { try c.expectWord("more") }
        }
        return combined(.binary(op, input, right), input, right, c.previous)
    }

    func extensionSymbol(_ c: inout Cursor) throws -> (String, String) {
        // The last segment of the path is the function.
        var namespace = String(try c.advance().text.dropFirst())
        try c.expect(.dot)
        var function = try c.advance().text
        while try c.match(.dot) {
            namespace += "." + function
            function = try c.advance().text
        }
        return (namespace, function)
    }

    // `failure of x` and `failure details of x`.
    func failureOf(_ c: inout Cursor, _ start: GesToken) throws -> GesExpression {
        try c.advance()
        try c.newlines()
        let details = try c.matchWord("details")
        if details { try c.newlines() }
        try c.expect(.of)
        try c.newlines()
        return node(.unary(details ? .failureDetailsOf : .failureOf, try expression(&c)), start, c.previous)
    }

    // The statement and the expression `fail tag [with details]` have the same parts.
    func failure(_ node: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(node)
        let start = try c.advance()
        let tag = try expression(&c)
        var details: GesExpression?
        if try c.match(.with) {
            try c.newlines()
            details = try expression(&c)
        }
        return self.node(.fail(tag, details), start, c.previous)
    }

    func unary(_ unary: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(unary)
        let start = c.current
        if start.kind == .identifier && start.text == "type" {
            // `type of x`.
            _ = try c.advance()
            try c.newlines()
            try c.expect(.of)
            try c.newlines()
            let value = try expression(&c)
            return node(.unary(.typeOf, value), start, c.previous)
        }
        if start.isIdentifier("failure") { return try failureOf(&c, start) }
        if Self.prefixOperators.contains(start.kind) {
            let op = try c.advance().kind
            // `strict` directly after `parse` is the mode word.
            var strict = false
            // As the parser decides: the mode word stands on the line of `parse`.
            if op == .keywordParse, c.current.line == c.previous.endLine { strict = try c.matchWord("strict") }
            let operation: GesUnaryOperator = op == .operatorMinus ? .negate : op == .keywordParse ? (strict ? .parseStrict : .parse) : op == .empty ? .empty : .not
            let value = try expression(&c)
            if operation == .parse || operation == .parseStrict { notes?.hideMessages() }
            // From the operator to the last consumed token.
            return .init(.unary(operation, value), location(start, c.previous))
        }
        var op = try c.advance().text
        try c.newlines()
        if op == "wrap" {
            try c.expectWord("degree")
            op = "wrapDegree"
        }
        if op == "round" {
            try c.expectWord("half")
            try c.newlines()
            let mode = try c.advance().text
            op = "roundHalf" + mode.prefix(1).uppercased() + mode.dropFirst()
        }
        let value: GesExpression
        if try c.match(.leftParen) {
            // A parenthesized operand belongs to the intrinsic: its parentheses add no depth.
            value = try expression(&c)
            try c.newlines()
            try c.expect(.rightParen)
        } else {
            value = try expression(&c)
        }
        if op == "sqrt" || op == "cbrt" {
            let exponent = node(.literal(.float(op == "sqrt" ? 0.5 : 1.0 / 3)), start, c.previous)
            return .init(.binary(.power, value, exponent), location(start, c.previous))
        }
        guard let operation = GesUnaryOperator(prefixText: op) else { throw Mismatch(token: unary.firstToken) }
        return operation == .chance ? drawing(.unary(operation, value), start, c.previous) : node(.unary(operation, value), start, c.previous)
    }

    // A node that draws a random value.
    func drawing(_ kind: GesExpression.Kind, _ start: GesToken, _ end: GesToken) -> GesExpression {
        let result = node(kind, start, end)
        notes?.draw(result.location)
        return result
    }

    func intrinsicCall(_ call: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(call)
        let start = c.current
        var op = try c.advance().text
        try c.newlines()
        if op == "distance", try c.match(.intrinsicSquared) { op = "distanceSquared" }
        if op == "length" {
            try c.expect(.intrinsicSquared)
            op = "lengthSquared"
        }
        if op == "angle" {
            try c.expectWord("between")
            op = "angleBetween"
        }
        try c.newlines()
        try c.expect(.leftParen)
        try c.newlines()
        var values: [GesExpression] = []
        if !(try c.match(.rightParen)) {
            while true {
                values.append(try expression(&c))
                try c.newlines()
                if try c.match(.comma) {
                    try c.newlines()
                    continue
                }
                try c.expect(.rightParen)
                break
            }
        }
        return node(.intrinsic(op, values), start, c.previous)
    }

    func clamp(_ clamp: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(clamp)
        let start = try c.advance()
        try c.newlines()
        let value = try expression(&c)
        try c.newlines()
        try c.expectWord("between")
        try c.newlines()
        let low = try expression(&c)
        try c.newlines()
        try c.expect(.operatorAnd)
        try c.newlines()
        let high = try expression(&c)
        return node(.intrinsic("clamp", [value, low, high]), start, c.previous)
    }

    func variadic(_ variadic: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(variadic)
        let start = try c.advance()
        try c.newlines()
        try c.expect(.of)
        var arguments = [try expression(&c)]
        while try c.match(.operatorAnd) { arguments.append(try expression(&c)) }
        return node(.intrinsic(start.text, arguments), start, c.previous)
    }

    func extensionCall(_ call: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(call)
        let start = c.current
        let (ns, function) = try extensionSymbol(&c)
        let name = c.previous
        try c.newlines()
        if c.is(.leftParen) {
            let call = node(.extensionCall(ns, function, try arguments(&c)), start, c.previous)
            notes?.call(call)
            return call
        }
        var operands: [GesArgument] = []
        if try c.match(.of) {
            operands = [.init(label: "_", value: try expression(&c))]
            while try c.match(.operatorAnd) { operands.append(.init(label: "_", value: try expression(&c))) }
        } else if c.isNode(.argument) {
            repeat { operands.append(try argument(c.takeNode())) } while c.isNode(.argument)
        } else if !c.atEnd {
            operands = [.init(label: "_", value: try expression(&c))]
        }
        // Without arguments the call ends at its name, before a line break read in search of them.
        let call = node(.extensionCall(ns, function, operands), start, operands.isEmpty ? name : c.previous)
        notes?.call(call)
        return call
    }

    func arguments(_ c: inout Cursor) throws -> [GesArgument] {
        try c.expect(.leftParen)
        try c.newlines()
        return try argumentsAfterOpening(&c)
    }

    func argumentsAfterOpening(_ c: inout Cursor) throws -> [GesArgument] {
        var result: [GesArgument] = []
        if try c.match(.rightParen) { return result }
        while true {
            result.append(try argument(c.takeNode(.argument)))
            try c.newlines()
            if try c.match(.comma) {
                try c.newlines()
                continue
            }
            if c.isNode(.argument) { continue }
            try c.expect(.rightParen)
            return result
        }
    }

    func argument(_ argument: GesSyntaxNode) throws -> GesArgument {
        var c = cursor(argument)
        let label = try argumentLabel(&c)
        if label == "kind" && (c.is(.fibonacci) || c.is(.factorial)) { return try seriesKindArgument(&c, argument.firstToken) }
        let value = try expression(&c)
        return .init(label: label, value: value, location: location(from: argument.firstToken, to: c.previousToken))
    }

    func argumentLabel(_ c: inout Cursor) throws -> String {
        guard c.isOwnToken, c.current.kind == .identifier || GesSyntaxParser.labelKeywords.contains(c.current.kind), c.peekSignificant(1).kind == .colon else { return "_" }
        let label = try c.advance().text
        try c.newlines()
        try c.expect(.colon)
        try c.newlines()
        return label
    }

    func seriesKindArgument(_ c: inout Cursor, _ start: Int) throws -> GesArgument {
        let kind = try c.advance()
        return .init(label: "kind", value: unranged(.literal(.text(kind.text)), kind, c.previous), location: location(from: start, to: c.previousToken))
    }

    func memberAccess(_ access: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(access)
        let target = try expression(&c)
        try c.expect(.dot)
        try c.newlines()
        let member = c.is(.handleMetaName) ? try c.advance().text : try c.fieldName()
        return ranged(.member(target, member), target)
    }

    func collectionAccess(_ access: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(access)
        // A combined selector without a source, such as `[:cartesian a, b]`, starts with its bracket.
        let target = c.is(.leftBracket) ? nil : try expression(&c)
        try c.expect(.leftBracket)
        try c.newlines()
        let result = try pipelineSteps(&c, target)
        try c.newlines()
        try c.expect(.rightBracket)
        return result
    }

    // Recursive binding keeps its frames small, as Debug builds reserve stack for every local of a function on each
    // call: the plain form reads its arguments here, and each data form binds in its own function.
    func typeConstructor(_ constructor: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(constructor)
        let type = try typeName(c.takeNode(.typeReference))
        try c.newlines()
        try c.expect(.leftParen)
        try c.newlines()
        if type == "series" && (c.is(.fibonacci) || c.is(.factorial)) { return try seriesConstructor(&c, type, constructor.firstToken) }
        if type == "handler" && c.is(.message) { return try handlerConstructor(&c, type, constructor.firstToken) }
        if type == "message" && c.isNode(.messageExpression) { return try messageConstructor(&c, type, constructor.firstToken) }
        if type == "type" && c.isNode(.typeReference) {
            let reference = try typeName(c.takeNode())
            try c.newlines()
            try c.expect(.rightParen)
            return node(.typeValue(reference), from: constructor.firstToken, to: c.previousToken)
        }
        let arguments = try argumentsAfterOpening(&c)
        notes?.type(type)
        return node(.constructor(type, arguments), from: constructor.firstToken, to: c.previousToken)
    }

    func seriesConstructor(_ c: inout Cursor, _ type: String, _ start: Int) throws -> GesExpression {
        let kind = try c.advance()
        // The series name, the handler literal and the tag list of these data forms have no range.
        var args: [GesArgument] = [.init(label: "_", value: unranged(.literal(.text(kind.text)), kind, c.previous))]
        try c.newlines()
        if try c.match(.comma) {
            repeat {
                try c.newlines()
                args.append(try argument(c.takeNode(.argument)))
                try c.newlines()
            } while try c.match(.comma)
        }
        try c.expect(.rightParen)
        return node(.constructor(type, args), from: start, to: c.previousToken)
    }

    func handlerConstructor(_ c: inout Cursor, _ type: String, _ start: Int) throws -> GesExpression {
        let name = try c.advance()
        try c.expect(.leftParen)
        try c.newlines()
        var parameters: [GesParameter] = []
        if !c.is(.rightParen) {
            repeat {
                try c.newlines()
                let token = c.current
                let label = try c.match(.underscore) ? "_" : try c.identifier()
                parameters.append(.init(label: label, name: label == "_" ? "literal_" + String(parameters.count) : label, type: nil, location: location(token)))
                try c.newlines()
            } while try c.match(.comma)
        }
        try c.expect(.rightParen)
        try c.newlines()
        try c.expect(.rightParen)
        notes?.literal(name.text, parameters.map(\.label))
        return node(.constructor(type, [.init(label: "_", value: unranged(.handler(name.text, parameters), name, c.previous))]), from: start, to: c.previousToken)
    }

    func messageConstructor(_ c: inout Cursor, _ type: String, _ start: Int) throws -> GesExpression {
        var args: [GesArgument] = [.init(label: "_", value: try messageLiteral(c.takeNode()))]
        try c.newlines()
        if c.isNode(.tagClause) {
            var t = cursor(try c.takeNode())
            try t.expect(.with)
            var tags = [try expression(&t)]
            try t.newlines()
            while try t.match(.comma) {
                try t.newlines()
                tags.append(try expression(&t))
                try t.newlines()
            }
            args.append(.init(label: "tags", value: unranged(.list(tags), tokens[start], c.previous)))
        }
        try c.newlines()
        try c.expect(.rightParen)
        return node(.constructor(type, args), from: start, to: c.previousToken)
    }

    func diceLiteral(_ literal: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(literal)
        let start = c.current
        let type = try typeNameCore(&c)
        try c.newlines()
        let bracket = try c.expect(.leftBracket)
        try c.newlines()
        var items: [GesExpression] = []
        if !c.is(.rightBracket) {
            repeat {
                try c.newlines()
                let token = c.current
                items.append(node(.literal(.integer(Int64(try positiveInteger(&c)))), token, c.previous))
                try c.newlines()
            } while try c.match(.comma)
        }
        try c.expect(.rightBracket)
        return node(.constructor(type, [.init(label: "_", value: node(.list(items), bracket, c.previous))]), start, c.previous)
    }

    func collectionFactory(_ factory: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(factory)
        let type = try typeNameCore(&c)
        try c.newlines()
        try c.expect(.leftBracket)
        try c.newlines()
        let selectToken = try c.expect(.selectorSelect)
        try c.newlines()
        let name = try c.identifier()
        try c.newlines()
        let range = c.isNode(.rangeExpression)
        let sequence: GesExpression
        if range {
            var r = cursor(try c.takeNode())
            let from = try r.advance()
            sequence = try rangeExpression(&r, from)
        } else {
            try c.expect(.in)
            try c.newlines()
            sequence = try expression(&c)
        }
        try c.newlines()
        var condition: GesExpression?
        if try c.matchWord("where") { condition = try expression(&c) }
        try c.newlines()
        try c.expect(.projectionArrow)
        let value = try expression(&c)
        let generated = node(.generated(type, name, sequence, range, condition, value), selectToken, c.previous)
        try c.newlines()
        try c.expect(.rightBracket)
        return generated
    }

    func rangeExpression(_ c: inout Cursor, _ start: GesToken) throws -> GesExpression {
        let from = try expression(&c)
        try c.newlines()
        try c.expect(.to)
        let to = try expression(&c)
        let step = try c.matchWord("step") ? try expression(&c) : nil
        return node(.range(from, to, step), start, c.previous)
    }

    func random(_ random: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(random)
        let start = try c.advance()
        try c.newlines()
        _ = try c.matchWord("from")
        let from = try expression(&c)
        try c.newlines()
        try c.expect(.to)
        let to = try expression(&c)
        return drawing(.random(from, to), start, c.previous)
    }

    func seededRandom(_ random: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(random)
        try c.advance()
        try c.newlines()
        // From `with`, as the parser starts the seeded random expression.
        let withToken = try c.expect(.with)
        let seed = try expression(&c)
        let body = try expression(&c)
        return drawing(.seeded(seed, body), withToken, c.previous)
    }

    func series(_ series: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(series)
        let start = try c.advance()
        try c.newlines()
        return node(.series(try c.advance().text), start, c.previous)
    }

    func dice(_ dice: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(dice)
        try c.advance()
        try c.newlines()
        try c.expectWord("dice")
        let start = c.previous
        try c.newlines()
        let count = try positiveInteger(&c)
        try c.newlines()
        let sides: Int
        if try c.matchWord("d") {
            sides = try positiveInteger(&c)
        } else {
            guard let value = Int64(try c.advance().text.dropFirst()) else { throw Mismatch(token: c.position) }
            sides = Int(clamping: value)
        }
        return drawing(.dice(count, sides), start, c.previous)
    }

    func positiveInteger(_ c: inout Cursor) throws -> Int {
        guard c.is(.float), let value = GesConstantFolding.number(GesNumberLiteral.read(c.current.text, allowGrouping: false))?.integerValue else { throw Mismatch(token: c.position) }
        try c.advance()
        return Int(clamping: value)
    }

    // A list or map literal from its opening bracket.
    func collection(_ literal: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(literal)
        let start = try c.expect(.leftBracket)
        try c.newlines()
        if try c.match(.colon) {
            try c.newlines()
            try c.expect(.rightBracket)
            return node(.map([]), start, c.previous)
        }
        if try c.match(.rightBracket) { return node(.list([]), start, c.previous) }
        // A non-empty literal starts at the last token before its first entry, as in the parser.
        let literalStart = c.previous
        if c.isNode(.mapEntry) {
            var pairs: [(String, GesExpression)] = []
            repeat {
                try c.newlines()
                var e = cursor(try c.takeNode())
                let token = e.current
                let key = try e.identifier()
                try e.expect(.colon)
                try e.newlines()
                let value = e.atEnd ? node(.literal(.boolean(true)), token, e.previous) : try expression(&e)
                pairs.append((key, value))
                try c.newlines()
            } while try c.match(.comma)
            try c.expect(.rightBracket)
            return node(.map(pairs), literalStart, c.previous)
        }
        var items: [GesExpression] = []
        repeat {
            items.append(try expression(&c))
            try c.newlines()
        } while try c.match(.comma)
        try c.expect(.rightBracket)
        return node(.list(items), literalStart, c.previous)
    }

    // A message literal; a send statement's literal starts at its emit or publish keyword.
    func messageLiteral(_ message: GesSyntaxNode, start: GesToken? = nil) throws -> GesExpression {
        var c = cursor(message)
        let name = try c.expect(.message)
        try c.newlines()
        let args = c.is(.leftParen) ? try arguments(&c) : []
        notes?.literal(name.text, args.map(\.label))
        return node(.message(name.text, args), start ?? name, c.previous)
    }

    func call(_ call: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(call)
        let start = try c.expect(.identifier)
        try c.newlines()
        let arguments = try arguments(&c)
        notes?.call(callableSignature(start.text, arguments.map(\.label)))
        return node(.call(start.text, arguments), start, c.previous)
    }

    func handlerLiteral(_ handler: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(handler)
        let start = try c.expect(.message)
        try c.newlines()
        let parameters = try parameters(&c, allowType: false)
        notes?.literal(start.text, parameters.map(\.label))
        return node(.handler(start.text, parameters), start, c.previous)
    }

    // Parentheses leave no semantic node; the enclosed expression keeps its own range.
    func store(_ store: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(store)
        let start = try c.advance()
        guard try c.match(.leftParen) else { return node(.store(start.text, nil, nil), start, start) }
        try c.newlines()
        let root = try expression(&c)
        try c.newlines()
        var part: GesExpression?
        if try c.match(.comma) {
            try c.newlines()
            part = try expression(&c)
            try c.newlines()
        }
        try c.expect(.rightParen)
        return node(.store(start.text, root, part), start, c.previous)
    }

    func parenthesized(_ parenthesized: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(parenthesized)
        try c.expect(.leftParen)
        let result = try expression(&c)
        try c.newlines()
        try c.expect(.rightParen)
        return result
    }

    // The part of a send after its emit or publish keyword; a delayed send statement owns that keyword.
    func sendBody(_ c: inout Cursor, publish: Bool, start: GesToken) throws -> GesExpression {
        try c.newlines()
        if try c.match(.on) { return try watchBody(&c, publish: publish, start: start) }
        var delay: GesExpression?
        var name: GesExpression?
        let after = try c.matchWord("after")
        let repeats = try !after && c.matchWord("every")
        if after || repeats {
            delay = try expression(&c)
            if try c.matchWord("named") { name = try expression(&c) }
        }
        let message = try expression(&c)
        notes?.send(message, message.location)
        var tags: [GesExpression] = []
        if c.isNode(.tagClause) {
            var t = cursor(try c.takeNode())
            try t.expect(.with)
            repeat { tags.append(try expression(&t)) } while try t.match(.comma)
        }
        return node(.send(publish, message, tags, delay, name, repeats), start, c.previous)
    }

    // `on [every] CONDITION of OPERAND [as name] [named key] Message(...)` after the send keyword.
    func watchBody(_ c: inout Cursor, publish: Bool, start: GesToken) throws -> GesExpression {
        try c.newlines()
        let every = try c.matchWord("every")
        try c.newlines()
        let condition: GesWatchKind =
            switch try c.advance().text {
            case "change": .change
            case "creation": .creation
            case "removal": .removal
            case "success": .success
            case "failure": .failure
            case "conflict": .conflict
            default: .result
            }
        try c.newlines()
        try c.expect(.of)
        try c.newlines()
        let watched = try expression(&c)
        var bound: String?
        if try c.match(.as) {
            try c.newlines()
            bound = try c.expect(.identifier).text
        }
        var name: GesExpression?
        if try c.matchWord("named") { name = try expression(&c) }
        var message = try expression(&c)
        notes?.send(message, message.location)
        var tags: [GesExpression] = []
        if c.isNode(.tagClause) {
            var t = cursor(try c.takeNode())
            try t.expect(.with)
            repeat { tags.append(try expression(&t)) } while try t.match(.comma)
        }
        var boundIndex = -1
        // The syntax validator placed the bound name as the whole value of one argument; the host fills that one in.
        if let bound, case .message(let messageName, var arguments) = message.kind {
            for (index, argument) in arguments.enumerated() {
                guard case .name(let identifier) = argument.value.kind, identifier == bound else { continue }
                arguments[index] = GesArgument(label: argument.label, value: GesExpression(.literal(.nothing), argument.value.location), location: argument.location)
                boundIndex = index
                break
            }
            message = GesExpression(.message(messageName, arguments), message.location)
        }
        let watch = GesWatch(publish: publish, condition: condition, every: every, watched: watched, name: name, message: message, tags: tags, boundIndex: boundIndex)
        return node(.watch(watch), start, c.previous)
    }

    func cancel(_ cancel: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(cancel)
        let start = try c.advance()
        if try c.matchWord("named") { return node(.cancel(1, nil), start, c.previous) }
        if try c.matchWord("all") { return node(.cancel(2, nil), start, c.previous) }
        return node(.cancel(0, try expression(&c)), start, c.previous)
    }

    func subscribe(_ subscribe: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(subscribe)
        let start = try c.advance()
        let target = try expression(&c)
        return node(.subscribe(start.text == "unsubscribe", target), start, c.previous)
    }

    func bindSend(_ send: GesSyntaxNode, publish: Bool, start: GesToken) throws -> GesExpression {
        var c = cursor(send)
        return try sendBody(&c, publish: publish, start: start)
    }

    // Each pipeline step is one selector node that extends the expression of the steps before it.
    // Each step binds in its own function, so that the frames of nested pipelines stay small.
    func pipelineSteps(_ c: inout Cursor, _ base: GesExpression?) throws -> GesExpression {
        var result = base
        repeat {
            try c.newlines()
            var s = cursor(try c.takeNode(.collectionSelector))
            result = try pipelineStep(&s, result)
            try c.newlines()
        } while c.isNode(.collectionSelector)
        return result!
    }

    func pipelineStep(_ s: inout Cursor, _ result: GesExpression?) throws -> GesExpression {
        if isCombinedSelector(s) { return try combinedStep(&s, result) }
        if try s.matchSelector(":split") { return try splitStep(&s, result) }
        guard let input = result else { throw Mismatch(token: s.position) }
        let selector = try self.selector(&s)
        return selectorAccess(input, selector, s.previousToken)
    }

    func isCombinedSelector(_ s: Cursor) -> Bool { s.isOwnToken && s.current.kind == .selector && Self.combinedSelectors.contains(s.current.text) }

    func combinedStep(_ s: inout Cursor, _ result: GesExpression?) throws -> GesExpression {
        let start = s.current
        let operation = String(try s.advance().text.dropFirst())
        try s.newlines()
        var sources = result.map { [$0] } ?? []
        sources.append(try expression(&s))
        while try s.match(.comma) {
            try s.newlines()
            sources.append(try expression(&s))
        }
        return node(.combined(operation == "zip" ? "lockstep" : operation, sources), start, s.previous)
    }

    func splitStep(_ s: inout Cursor, _ result: GesExpression?) throws -> GesExpression {
        guard let input = result else { throw Mismatch(token: s.position) }
        try s.newlines()
        try s.expect(.on)
        try s.newlines()
        let whitespace = try s.matchWord("whitespace")
        let delimiter = whitespace ? node(.literal(.nothing), s.previous, s.previous) : try expression(&s)
        return ranged(.constructor(whitespace ? "__splitWhitespace" : "__split", whitespace ? [.init(label: "_", value: input)] : [.init(label: "_", value: input), .init(label: "_", value: delimiter)]), input)
    }

    func selectorAccess(_ input: GesExpression, _ selector: GesSelector, _ end: Int) -> GesExpression {
        if case .store(let typeName, let root, nil) = input.kind {
            if selector.operation == "argmax" || selector.operation == "argmin" {
                // `@X[:argmax e => …]` runs over the records and gives the handle of the winner, from the keys in the same order.
                var arg = selector
                arg.keys = ranged(.storeRead(typeName, root, .keys), input)
                return combined(.selector(ranged(.storeRead(typeName, root, .values), input), arg), input, nil, tokens[end])
            }
            if let read = Self.storeSelector(selector) { return combined(.storeRead(typeName, root, read), input, nil, tokens[end]) }
        }
        let access = combined(.selector(input, selector), input, nil, tokens[end])
        // The object-pattern selector has no range, which leaves the whole access without one.
        return selector.operation == "objectMatch" ? GesExpression(access.kind, access.location.withoutRange) : access
    }

    // The selectors a store reads directly: `[:count]` without a condition, `[:keys]`, `[:values]`, `[:entries]`, `[:bytes]`
    // and `[:entryBytes]`; the last two bind as an index by their tag, as in C#.
    static func storeSelector(_ selector: GesSelector) -> GesStoreSelector? {
        switch selector.operation {
        case "count": selector.names.isEmpty && selector.expressions.isEmpty ? .count : nil
        case "keys": .keys
        case "values": .values
        case "entries": .entries
        case "index":
            if case .literal(let value) = selector.expressions[0].kind, value.kind == .tag, let name = value.textValue {
                name == "bytes" ? .bytes : name == "entryBytes" ? .entryBytes : nil
            } else {
                nil
            }
        default: nil
        }
    }

    func selector(_ c: inout Cursor) throws -> GesSelector {
        if !(c.isOwnToken && c.current.kind.isSelector) { return try indexSelector(&c) }
        if c.current.text == ":bytes" || c.current.text == ":entryBytes" { return try sizeSelector(&c) }
        let start = c.currentIndex
        var s = try selectorWord(&c)
        try selectorClauses(&c, &s, start)
        finishSelector(&s, location(from: start, to: c.previousToken))
        return s
    }

    // The word and the end of a selector stand apart from `selector`, whose frame every nested selector repeats.
    func selectorWord(_ c: inout Cursor) throws -> GesSelector {
        let op = String(try c.advance().text.dropFirst())
        try c.newlines()
        return GesSelector(operation: op)
    }

    func finishSelector(_ s: inout GesSelector, _ place: GesSourceLocation) {
        let op = s.operation
        if op == "highest" { s.operation = "max" }
        if op == "lowest" { s.operation = "min" }
        s.location = place
        if op == "shuffle" || op == "choose" && (s.mode == "random" || !s.weightNames.isEmpty) { notes?.draw(place) }
    }

    func sizeSelector(_ c: inout Cursor) throws -> GesSelector {
        let token = try c.advance()
        return .init(operation: "index", expressions: [node(.literal(.tag(String(token.text.dropFirst()))), token, token)])
    }

    func indexSelector(_ c: inout Cursor) throws -> GesSelector { .init(operation: "index", expressions: [try expression(&c)]) }

    // What follows the word of a selector, found in a function of its own, because an unoptimized build reserves stack for every comparison.
    private enum SelectorClauses {
        case none, condition, lambda, fold, key, sort, contains, term, draw, choose, take, has, unknown
    }

    private static func clauses(of op: String, ends: Bool) -> SelectorClauses {
        switch op {
        case "keys", "values", "entries", "shuffle", "reverse": .none
        case "any", "all", "filter": .condition
        case "count", "first", "last", "single": ends ? .none : .condition
        case "foreach", "select", "min", "max", "highest", "lowest": .lambda
        case "sum", "average", "argmax", "argmin": ends ? .none : .lambda
        case "fold", "reduce": .fold
        case "map", "group", "order": .key
        case "distinct": ends ? .none : .key
        case "sort": .sort
        case "contains": .contains
        case "term": .term
        case "draw": .draw
        case "choose": .choose
        case "take", "drop": .take
        case "has": .has
        default: .unknown
        }
    }

    // The clauses after the selector word; the forms with several parts bind in their own functions.
    func selectorClauses(_ c: inout Cursor, _ s: inout GesSelector, _ start: Int) throws {
        switch Self.clauses(of: s.operation, ends: c.atEnd) {
        case .none: break
        case .condition: try bindingClause(&c, &s, word: "where")
        case .lambda: try bindingClause(&c, &s, word: nil)
        case .fold: try foldClauses(&c, &s)
        case .key: try keyClause(&c, &s)
        case .sort: s.mode = try direction(&c)
        case .contains: try containsClause(&c, &s)
        case .term: try termClause(&c, &s)
        case .draw: s.count = try positiveInteger(&c)
        case .choose: try chooseClauses(&c, &s, start)
        case .take: try takeClauses(&c, &s)
        case .has: try hasClause(&c, &s)
        case .unknown: throw Mismatch(token: c.position)
        }
    }

    func foldClauses(_ c: inout Cursor, _ s: inout GesSelector) throws {
        s.accumulator = try c.identifier()
        if s.operation == "fold" {
            try c.expect(.be)
            s.expressions.append(try expression(&c))
        }
        try c.expect(.comma)
        try c.newlines()
        s.names = try bindingNames(&c)
        s.name = s.names[0]
        try c.expect(.projectionArrow)
        try c.newlines()
        s.expressions.append(try expression(&c))
    }

    func containsClause(_ c: inout Cursor, _ s: inout GesSelector) throws {
        if c.isWord("all") || c.isWord("any") { s.mode = try c.advance().text }
        s.expressions = [try expression(&c)]
    }

    func termClause(_ c: inout Cursor, _ s: inout GesSelector) throws { s.expressions = [try expression(&c)] }

    func takeClauses(_ c: inout Cursor, _ s: inout GesSelector) throws {
        if c.isWord("first") || c.isWord("last") || c.isWord("highest") || c.isWord("lowest") {
            s.mode = try c.advance().text
            s.count = try positiveInteger(&c)
        } else {
            s.operation = "takePattern"
            try pattern(c.takeNode(.dicePattern), &s)
        }
    }

    func hasClause(_ c: inout Cursor, _ s: inout GesSelector) throws {
        if c.isNode(.objectPattern) {
            s.operation = "objectMatch"
            s.expressions = [try objectPattern(c.takeNode())]
        } else {
            s.operation = "hasPattern"
            try pattern(c.takeNode(.dicePattern), &s)
        }
    }

    func objectPattern(_ pattern: GesSyntaxNode) throws -> GesExpression {
        var c = cursor(pattern)
        let start = try c.expect(.leftBracket)
        try c.newlines()
        var entries: [(String, GesExpression)] = []
        if c.isNode(.objectPatternEntry) {
            repeat {
                try c.newlines()
                var e = cursor(try c.takeNode(.objectPatternEntry))
                let key = try e.identifier()
                try e.expect(.colon)
                try e.newlines()
                entries.append((key, e.isNode(.objectPattern) ? try objectPattern(e.takeNode()) : try expression(&e)))
                try c.newlines()
            } while try c.match(.comma)
        }
        try c.newlines()
        try c.expect(.rightBracket)
        return node(.objectPattern(entries), start, c.previous)
    }

    func bindingClause(_ c: inout Cursor, _ s: inout GesSelector, word: String?) throws {
        s.names = try bindingNames(&c)
        s.name = s.names[0]
        if let word { try c.expectWord(word) } else { try c.expect(.projectionArrow) }
        s.expressions = [try expression(&c)]
    }

    func keyClause(_ c: inout Cursor, _ s: inout GesSelector) throws {
        let op = s.operation
        if op == "map" {
            s.names = try bindingNames(&c)
            s.name = s.names[0]
            try c.expectWord("by")
        } else {
            try c.expectWord("by")
            s.names = try bindingNames(&c)
            s.name = s.names[0]
            try c.expect(.projectionArrow)
        }
        s.expressions = [try expression(&c)]
        if op == "map", try c.match(.projectionArrow) { s.expressions.append(try expression(&c)) }
        if op == "order" { s.mode = try direction(&c) }
    }

    func direction(_ c: inout Cursor) throws -> String {
        try c.newlines()
        return try c.advance().text
    }

    func chooseClauses(_ c: inout Cursor, _ s: inout GesSelector, _ start: Int) throws {
        s.name = ""
        s.count = try positiveInteger(&c)
        try c.newlines()
        if try c.matchWord("at") {
            try c.expect(.keywordRandom)
            s.mode = "random"
        }
        try c.newlines()
        if c.isOwnToken && c.current.isWord && (c.peekSignificant(1).isIdentifier("where") || c.peekSignificant(1).kind == .comma) {
            try bindingClause(&c, &s, word: "where")
        }
        try c.newlines()
        if try c.matchWord("weighted") { try weightClause(&c, &s, start) }
    }

    func weightClause(_ c: inout Cursor, _ s: inout GesSelector, _ start: Int) throws {
        try c.expectWord("by")
        s.weightNames = try bindingNames(&c)
        s.weightName = s.weightNames[0]
        try c.expect(.projectionArrow)
        if s.expressions.isEmpty { s.expressions = [node(.literal(.boolean(true)), from: start, to: c.previousToken)] }
        s.expressions.append(try expression(&c))
    }

    func pattern(_ pattern: GesSyntaxNode, _ s: inout GesSelector) throws {
        var c = cursor(pattern)
        if try patternCount(&c, &s) { s.expressions = [try expression(&c)] }
    }

    // The words of a pattern before its face, and whether a face follows.
    func patternCount(_ c: inout Cursor, _ s: inout GesSelector) throws -> Bool {
        if try c.matchWord("full") {
            try c.expectWord("house")
            s.mode = "fullHouse"
            return false
        }
        if try c.matchWord("straight") {
            s.mode = "straight"
            return false
        }
        let token = try c.advance()
        s.count = ["pair": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7][token.text] ?? 0
        s.mode = "kind"
        try c.newlines()
        // `pair` takes an optional face; the larger counts take a face or `a kind`.
        if token.text == "pair" {
            guard try c.match(.of) else { return false }
        } else {
            try c.expect(.of)
            try c.newlines()
            if try c.matchWord("a") {
                try c.newlines()
                try c.expectWord("kind")
                return false
            }
        }
        s.mode = "face"
        return true
    }
}
