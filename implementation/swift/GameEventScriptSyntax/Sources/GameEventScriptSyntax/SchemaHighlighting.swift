// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Categorizes schema source token by token, also after an error: keywords, type names, tags, constants, numbers, texts and
// comments. The diagnostic is the reader's.
enum GesSchemaHighlighting {
    private static let keywords: Set<String> = [
        "schema", "message", "messages", "constant", "parameter", "as", "be", "between", "and", "wrapping", "step", "delta", "within", "integer", "optional", "key", "max", "exactly", "depth", "tags",
        "wire", "model", "let", "default", "true", "false", "abstract", "shared", "packed",
        "with", "all", "without", "computed", "by", "when", "otherwise", "or", "not", "of", "min", "clamp", "abs", "has",
        "sqrt", "cbrt", "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "hypot", "exp", "ln", "floor", "ceil", "truncate", "round", "rad", "deg",
        "network", "client", "server", "sends", "publishes", "reliable", "latest", "bulk", "at", "most", "every", "handle", "attached", "keyed", "versioned", "owns", "subscribes", "projection", "sending", "accepting", "conflicts", "where",
    ]

    static func highlight(_ text: String, _ spans: inout GesSpanBuilder) -> [GesSpanBuilder.Diagnostic] {
        let bytes = spans.bytes
        var position = 0
        var previous = ""
        // Whether the token before the current one, spaces aside, is the type `:Handler`, which `in` may follow.
        var afterHandler = false
        // Whether that token is the type `:Type`, which `named` may follow.
        var afterType = false
        // Whether that token is the type `:Duration`, which `exact` and `calendar` may follow.
        var afterDuration = false
        // Whether a `name in` or `covering` clause of the field stands before the current token, which `or first` and `unless` may follow.
        var names = false
        // Whether the current token stands in the clauses of a lease type, after `leases @Root`, where `idle` and `grace` are keywords.
        var lease = false
        // Whether the current token stands in an `extension` or `external` block, where a word before ':' is an argument, a field or a
        // label and never a keyword, and which of both it is.
        var inExtension = false
        var inExternal = false
        // Where the type before the current token ends, whose `(unit)` names any one unit in such a block.
        var typeEnd = -1
        // How deep the current token stands in the parentheses of a `constructor`, 0 before them and -1 elsewhere, and whether the
        // name of an argument comes next, which is never a keyword.
        var constructor = -1
        var argument = false
        // Whether the token before the current one, spaces aside, is `function` or `predicate` at the start of a member of that block.
        var member = false
        // Whether the current token stands behind `imports Name` (1) or in the block that follows (2), whether an import may start there,
        // and whether the labels of `leading (...)` stand there.
        var imports = 0
        var entry = false
        var labels = false
        // Where the word `by` of an import ended, which `name` follows.
        var by: Int?
        if bytes.starts(with: [0xEF, 0xBB, 0xBF]) {
            spans.add(0, 3, .plain)
            position = 3
        }
        // Where the first word of the source stands, whose `module` declares the module before a name on its line.
        let first = firstWord(bytes, position)
        while position < bytes.count {
            let start = position
            if start == first, let name = moduleNameStart(bytes, start) {
                spans.add(start, start + 6, .keyword)
                spans.add(start + 6, name, .plain)
                position = pathEnd(bytes, name)
                spans.add(name, position, .module)
                continue
            }
            let byte = bytes[position]
            let next = position + 1 < bytes.count ? bytes[position + 1] : 0
            var kind = GesSyntaxKind.plain
            if byte == 47 && next == 47 {
                while position < bytes.count && bytes[position] != 13 && bytes[position] != 10 { position += 1 }
                kind = .comment
            } else if byte == 58 && GesNames.upper(next) {
                position = GesNames.upperNameEnd(bytes, wordEnd(bytes, position + 1))
                spans.add(start, position, .type)
                typeEnd = position
                entry = false
                previous = ""
                names = false
                afterHandler = bytes[start..<position].elementsEqual(":Handler".utf8)
                afterType = bytes[start..<position].elementsEqual(":Type".utf8)
                afterDuration = bytes[start..<position].elementsEqual(":Duration".utf8)
                continue
            } else if inExtension && previous == "extension" || imports == 2, byte == 58, let end = namespaceEnd(bytes, position) {
                // The namespace of an extension with its colon, as a script writes it in a call.
                position = end
                entry = false
                kind = .builtin
            } else if byte == 64 && GesNames.upper(next) {
                // A handle type `@Name`, with a directly following projection `(:Name)` and `~` for its version.
                position = GesNames.handleProjectionEnd(bytes, GesNames.upperNameEnd(bytes, wordEnd(bytes, position + 1)))
                if position < bytes.count && bytes[position] == 126 { position += 1 }
                spans.add(start, position, .type)
                previous = ""
                afterHandler = true
                entry = false
                afterType = false
                afterDuration = false
                continue
            } else if byte == 64 && GesNames.lower(next) && start > 0 && bytes[start - 1] == 46 {
                // A meta member of a handle in a visibility rule, `self.@root`.
                position = wordEnd(bytes, position + 1)
                kind = .builtin
            } else if byte == 35 && (GesNames.lower(next) || GesNames.upper(next)) {
                position = wordEnd(bytes, position + 1)
                kind = .tag
            } else if byte == 36 && (GesNames.lower(next) || GesNames.upper(next)) {
                position = wordEnd(bytes, position + 1)
                kind = .constant
            } else if GesNames.digit(byte) || (byte == 45 && GesNames.digit(next)) {
                position += 1
                while position < bytes.count && !isNumberEnd(bytes, position) { position += 1 }
                kind = .number
            } else if byte == 34 || byte == 39 {
                // A text literal of a default ends at its closing quote, a doubled quote inside it, or else at the line's end.
                position = textEnd(bytes, position)
                kind = .string
            } else if byte == 96, let quoted = quotedEnd(bytes, position) {
                // A name in backticks is a name, also where its word is a keyword.
                position = quoted
                kind = .identifier
            } else if imports == 2 && GesNames.lower(byte) {
                // The words of an import are keywords where an import has them; every other one is a label or starts a module.
                position = wordEnd(bytes, position)
                let word = String(decoding: bytes[start..<position], as: UTF8.self)
                let opens: Bool = entry && word == "open" && importFollows(bytes, position, module: true)
                let directs: Bool = (word == "inbound" || word == "outbound") && importFollows(bytes, position, module: false)
                let named: Bool = word == "name" && by.map { end in bytes[end..<start].allSatisfy { $0 == 32 || $0 == 9 } } == true
                let form: Bool = !entry && (word == "from" || word == "partial" || word == "leading" || word == "by" || named)
                let keyword: Bool = !labels && (opens || directs || form)
                if !keyword && !labels { position = pathEnd(bytes, start) }
                spans.add(start, position, keyword ? .keyword : labels ? .identifier : .module)
                entry = keyword && (word == "open" || word == "from")
                by = keyword && word == "by" ? position : nil
                continue
            } else if GesNames.lower(byte) || GesNames.upper(byte) {
                position = wordEnd(bytes, position)
                if GesNames.upper(byte) { position = GesNames.upperNameEnd(bytes, position) }
                let word = String(decoding: bytes[start..<position], as: UTF8.self)
                if member || argument || (inExtension || inExternal) && followedByColon(bytes, position) {
                    spans.add(start, position, member ? .function : .identifier)
                    member = false
                    argument = false
                    previous = ""
                    afterHandler = false
                    afterType = false
                    afterDuration = false
                    continue
                }
                // `extension` is a keyword only before a namespace that is no label, `function` and `predicate` before a name and `(`;
                // `external` only before the name of a type, `constructor` in its block before `(`, and `unit` in both blocks as the
                // whole of a type's parentheses.
                let opens: Bool = word == "extension" && extensionFollows(bytes, position)
                if opens { inExtension = true }
                let declares: Bool = word == "external" && declaresName(bytes, position)
                if declares { inExternal = true }
                let constructs: Bool = inExternal && word == "constructor" && nextIs(bytes, position, 40)
                if constructs { constructor = 0 }
                let unit: Bool = (inExtension || inExternal) && word == "unit" && isUnit(bytes, start, position, typeEnd)
                let collects: Bool = word == "imports" && messageFollows(bytes, position)
                if collects { imports = 1 }
                entry = false
                let external: Bool = declares || constructs || unit || collects
                member = inExtension && (word == "function" || word == "predicate") && memberFollows(bytes, position)
                // The words of `round half even`, `round half up` and `round half down` are keywords only there, and
                // `state` is a keyword only in `sending state`, `changes` and `from` only in `accepting changes from`; `to`, `id`, `part`, `revision` and `hash` only in a handle's
                // `attached to`, `with id`, `with part`, `versioned by revision` and `versioned by hash`; `keep` and `reject` only in
                // `conflicts keep` and `conflicts reject`, `overwrite` only in `without overwrite`;
                // `on`, `remove` and a removal policy only in `on remove keep`, `on remove cascade` and `on remove restrict`; `type` only before the type name
                // of a declaration, `type :Name`, so a field or label `type:` stays a name. The anchors of dependent fields are
                // keywords only in their phrases: `path in`, `name in`, `argument of`, `type at`, `value of`, `:Handler in`, `@Name in`,
                // `with roots`, `relative to`, `to enclosing`, and `relative`, `covering` and `untrimmed` where no `:` makes them a field or
                // label; `trim`, `text` and `from` only in `trim text from`;
                // `named` only after `:Type`, `exact` and `calendar` only after `:Duration`; `block` only before `word`, `value` or `body`, which are keywords only after it;
                // `first` only in `or first` and `unless` only after `name in f` or `covering f`;
                // `leases` only before `@` and `idle` and `grace` only after it;
                // `open` and `extend` only before `schema`, `imports` only before a name with an uppercase letter;
                // `visible` only before `where`, and `self` and `party` where no `:` makes them a field and no `.` a member. Separate
                // typed locals keep the expression below the type checker's limit.
                let enclosing: Bool = previous == "to" && word == "enclosing" || word == "named" && afterType
                let durationForm: Bool = (word == "exact" || word == "calendar") && afterDuration
                let blockPart: Bool = word == "word" || word == "value" || word == "body"
                let block: Bool = word == "block" && ["word", "value", "body"].contains(nextWord(bytes, position)) || previous == "block" && blockPart
                let afterDot: Bool = start > 0 && bytes[start - 1] == 46
                let visibility: Bool =
                    word == "visible" && nextWord(bytes, position) == "where" || (word == "self" || word == "party") && !followedByColon(bytes, position) && !afterDot
                let policy: Bool = word == "keep" || word == "cascade" || word == "restrict"
                let removal: Bool = word == "on" && nextWord(bytes, position) == "remove" || previous == "on" && word == "remove" || previous == "on remove" && policy
                let chosen: Bool = (previous == "or" && word == "first" || word == "unless") && names && !followedByColon(bytes, position)
                let leases: Bool = word == "leases" && handleFollows(bytes, position) || lease && (word == "idle" || word == "grace")
                let extends: Bool = (word == "open" || word == "extend") && nextWord(bytes, position) == "schema"
                let trim: Bool = word == "trim" && nextWord(bytes, position) == "text" || previous == "trim" && word == "text" || previous == "trim text" && word == "from"
                let mode =
                    previous == "round" && word == "half" || previous == "half" && (word == "even" || word == "up" || word == "down") || previous == "sending" && word == "state"
                    || previous == "accepting" && word == "changes" || previous == "changes" && word == "from"
                    || previous == "attached" && word == "to" || previous == "with" && (word == "id" || word == "part") || previous == "by" && (word == "revision" || word == "hash") && !names
                    || previous == "conflicts" && (word == "keep" || word == "reject") || previous == "without" && word == "overwrite"
                    || word == "type" && declaresName(bytes, position)
                    || (word == "path" || word == "name") && nextWord(bytes, position) == "in"
                    || (word == "argument" || word == "value") && nextWord(bytes, position) == "of"
                    || word == "type" && nextWord(bytes, position) == "at" || word == "in" && (previous == "path" || previous == "name" || afterHandler)
                    || previous == "with" && word == "roots" || previous == "relative" && word == "to"
                    || enclosing
                    || durationForm
                    || block
                    || visibility
                    || opens
                    || external
                    || member
                    || removal
                    || chosen
                    || leases
                    || extends
                    || trim
                    || (word == "relative" || word == "covering" || word == "untrimmed") && !followedByColon(bytes, position)
                // `all` is no keyword as the list selector `[:all item where …]`, whose siblings are none either.
                let selector = word == "all" && start > 0 && bytes[start - 1] == 58
                kind = keywords.contains(word) && !selector || mode ? .keyword : GesNames.upper(byte) ? .message : .identifier
                let named: Bool = previous == "name" && word == "in" || word == "covering"
                names = named || names && word != "computed" && word != "where" && !followedByColon(bytes, position)
                lease = leases
                previous = previous == "on" && word == "remove" ? "on remove" : previous == "trim" && word == "text" ? "trim text" : word
                afterHandler = false
                afterType = false
                afterDuration = false
                spans.add(start, position, kind)
                continue
            } else {
                position += 1
                while position < bytes.count && bytes[position] & 0xC0 == 0x80 { position += 1 }
                if imports > 0 {
                    if byte == 123 { imports = 2 }
                    labels = byte == 40 || labels && byte != 41
                    entry = byte == 123 || byte == 44 || byte == 13 || byte == 10 || entry && (byte == 32 || byte == 9)
                }
                if byte == 125 {
                    imports = 0
                    inExtension = false
                    inExternal = false
                    constructor = -1
                } else if constructor >= 0 {
                    if byte == 40 {
                        constructor += 1
                    } else if byte == 41 {
                        constructor -= 1
                        if constructor <= 0 { constructor = -1 }
                    }
                    if byte != 32 && byte != 9 && byte != 13 && byte != 10 { argument = constructor == 1 && (byte == 40 || byte == 44) }
                }
            }
            if kind != .plain || (byte != 32 && byte != 9 && byte != 13 && byte != 10) {
                previous = ""
                afterHandler = false
                afterType = false
                afterDuration = false
            }
            spans.add(start, position, kind)
        }
        guard let error = GesSchemaSourceReader.read(text).error else { return [] }
        var end = error.offset + 1
        while end < bytes.count && bytes[end] & 0xC0 == 0x80 { end += 1 }
        return [.init(code: error.code, message: error.message, start: error.offset, end: min(end, bytes.count))]
    }

    /// The end of a name in backticks on one line, or nil where the backtick closes none.
    private static func quotedEnd(_ bytes: [UInt8], _ start: Int) -> Int? {
        let end = wordEnd(bytes, start + 1)
        return end > start + 1 && end < bytes.count && bytes[end] == 96 ? end + 1 : nil
    }

    /// The end of a text literal: after its closing quote, where a doubled quote stays inside, or at the end of its line.
    private static func textEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        let quote = bytes[start]
        var position = start + 1
        while position < bytes.count && bytes[position] != 13 && bytes[position] != 10 {
            position += 1
            if bytes[position - 1] != quote { continue }
            if position < bytes.count && bytes[position] == quote {
                position += 1
            } else {
                return position
            }
        }
        return position
    }

    private static func wordEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        var position = start
        while position < bytes.count && GesNames.alnum(bytes[position]) { position += 1 }
        return position
    }

    // Whether a type name `:Name` follows, after optional spaces, the word that ends at `position`.
    private static func declaresName(_ bytes: [UInt8], _ position: Int) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at + 1 < bytes.count && bytes[at] == 58 && GesNames.upper(bytes[at + 1])
    }

    // The end of an extension's namespace `:a.b` that starts at `position`, or nil where none does.
    private static func namespaceEnd(_ bytes: [UInt8], _ position: Int) -> Int? {
        if position + 1 >= bytes.count || bytes[position] != 58 || !GesNames.lower(bytes[position + 1]) { return nil }
        return pathEnd(bytes, position + 1)
    }

    // The end of the lowercase names joined by dots that start at `position`.
    private static func pathEnd(_ bytes: [UInt8], _ position: Int) -> Int {
        var end = wordEnd(bytes, position)
        while end + 1 < bytes.count && bytes[end] == 46 && GesNames.lower(bytes[end + 1]) { end = wordEnd(bytes, end + 1) }
        return end
    }

    // Where the first token after whitespace and comments stands.
    private static func firstWord(_ bytes: [UInt8], _ position: Int) -> Int {
        var at = position
        while at < bytes.count {
            if bytes[at] == 32 || bytes[at] == 9 || bytes[at] == 13 || bytes[at] == 10 {
                at += 1
            } else if bytes[at] == 47 && at + 1 < bytes.count && bytes[at + 1] == 47 {
                while at < bytes.count && bytes[at] != 13 && bytes[at] != 10 { at += 1 }
            } else {
                break
            }
        }
        return at
    }

    // Where the name after `module` and spaces starts, if that word stands at `position` and a lowercase name follows it, or nil.
    private static func moduleNameStart(_ bytes: [UInt8], _ position: Int) -> Int? {
        if !bytes[position...].starts(with: "module".utf8) { return nil }
        var at = position + 6
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at > position + 6 && at < bytes.count && GesNames.lower(bytes[at]) ? at : nil
    }

    // Whether a namespace follows, after optional spaces, the word that ends at `position`; a field's label has a colon of its own.
    private static func extensionFollows(_ bytes: [UInt8], _ position: Int) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        guard let end = namespaceEnd(bytes, at) else { return false }
        return !followedByColon(bytes, end)
    }

    // Whether the name of a member and its `(` follow, after spaces, the word that ends at `position`.
    private static func memberFollows(_ bytes: [UInt8], _ position: Int) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        if at == position || at == bytes.count || !GesNames.lower(bytes[at]) { return false }
        at = wordEnd(bytes, at)
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at < bytes.count && bytes[at] == 40
    }

    // Whether a handle type `@Name` follows, after optional spaces, the word that ends at `position`.
    private static func handleFollows(_ bytes: [UInt8], _ position: Int) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at + 1 < bytes.count && bytes[at] == 64 && GesNames.upper(bytes[at + 1])
    }

    // The word after spaces that follows the word ending at `position`, or empty.
    private static func nextWord(_ bytes: [UInt8], _ position: Int) -> String {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at == position ? "" : String(decoding: bytes[at..<wordEnd(bytes, at)], as: UTF8.self)
    }

    // Whether an import follows, after spaces, the word that ends at `position`: one that starts with a name or, where that is allowed, a module.
    private static func importFollows(_ bytes: [UInt8], _ position: Int, module: Bool) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        if at == bytes.count || module && at == position { return false }
        return GesNames.upper(bytes[at]) || bytes[at] == 58 || bytes[at] == 64 || module && GesNames.lower(bytes[at])
    }

    // Whether the name of a message or a set follows, after spaces, the word that ends at `position`.
    private static func messageFollows(_ bytes: [UInt8], _ position: Int) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at > position && at < bytes.count && GesNames.upper(bytes[at])
    }

    // Whether `:` follows the word that ends at `position`, after optional spaces: a field or a label.
    private static func followedByColon(_ bytes: [UInt8], _ position: Int) -> Bool { nextIs(bytes, position, 58) }

    // Whether a character follows, after optional spaces, the word that ends at `position`.
    private static func nextIs(_ bytes: [UInt8], _ position: Int, _ byte: UInt8) -> Bool {
        var at = position
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at < bytes.count && bytes[at] == byte
    }

    // Whether the word from `start` to `end` stands alone in the parentheses after a type that ends at `typeEnd`.
    private static func isUnit(_ bytes: [UInt8], _ start: Int, _ end: Int, _ typeEnd: Int) -> Bool {
        if !nextIs(bytes, end, 41) { return false }
        var at = start
        while at > 0 && (bytes[at - 1] == 32 || bytes[at - 1] == 9) { at -= 1 }
        if at == 0 || bytes[at - 1] != 40 { return false }
        at -= 1
        while at > 0 && (bytes[at - 1] == 32 || bytes[at - 1] == 9) { at -= 1 }
        return at == typeEnd
    }

    private static func isNumberEnd(_ bytes: [UInt8], _ index: Int) -> Bool {
        switch bytes[index] {
        case 32, 9, 13, 10, 44, 40, 41, 123, 125, 91, 93, 124, 35: return true
        case 47: return index + 1 < bytes.count && bytes[index + 1] == 47
        default: return false
        }
    }
}
