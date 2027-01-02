// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Reading on behind an error, so that all errors of a document are reported (specs/Documents.md#all-errors). Only the reading that
// asks for them takes this way; every other one ends at the first error and pays nothing for it.

extension GesDocumentReader {
    /// What a document's reader keeps while it reads on behind errors: the errors, and where reading goes on in text whose brackets
    /// do not match.
    final class Recovery {
        /// Text in which a bracket lacks its partner. Nobody knows which entries belong where in it, so it has one error, its first, and
        /// its entries tell nothing. Where the first is one of a value, which is wrong wherever it belongs, the bracket is an error too.
        struct Unbalanced {
            let start: Int
            let end: Int
            /// The first bracket without a partner in it.
            let bracket: Int
            var isReported = false
        }

        private let bytes: [UInt8]
        fileprivate(set) var errors: [GesDocumentDiagnostic] = []
        /// Where the containers begin in which an entry failed to read.
        fileprivate(set) var broken: Set<Int> = []
        fileprivate var lastBroken = -1
        /// In order and apart.
        private var unbalanced: [Unbalanced] = []
        /// Where reading goes on behind each opening bracket: behind its partner, or where the text it leaves open ends.
        fileprivate var ends: [Int: Int] = [:]
        /// The closing brackets without a partner, which close nothing.
        private var strays: Set<Int> = []
        /// Where the lines begin that do not begin in a text, while the brackets are matched.
        private var lines = [0]
        /// The end of the line on which the last entry failed to read.
        fileprivate var spoiltLine = 0

        init(_ bytes: [UInt8]) {
            self.bytes = bytes
            balance()
        }

        fileprivate func markBroken(_ start: Int) {
            broken.insert(start)
            lastBroken = max(lastBroken, start)
        }

        fileprivate func report(_ error: GesDocumentDiagnostic) {
            if let index = unbalancedIndex(at: error.start) {
                if unbalanced[index].isReported { return }
                unbalanced[index].isReported = true
                switch error.code {
                case GesDocumentDiagnostic.unquotedText, GesDocumentDiagnostic.invalidLiteral, GesDocumentDiagnostic.unknownUnit, GesDocumentDiagnostic.ambiguousUnit, GesDocumentDiagnostic.unknownType, GesDocumentDiagnostic.invalidHandle:
                    let bracket = unbalanced[index].bracket
                    note(GesDocumentDiagnostic(isStray(bracket) ? GesDocumentDiagnostic.unexpectedToken : GesDocumentDiagnostic.unclosedBracket, bracket, bracket + 1))
                default: break
                }
            }
            note(error)
        }

        // Keeps the errors by place. They come nearly in this order.
        fileprivate func note(_ error: GesDocumentDiagnostic) {
            var index = errors.count
            while index > 0 && errors[index - 1].start > error.start { index -= 1 }
            errors.insert(error, at: index)
        }

        fileprivate func isStray(_ position: Int) -> Bool { strays.contains(position) }

        // Where an entry with an error ends, at the error or behind it: at a comma unless its key is broken, at the end of a line or at a
        // bracket that closes its container, and a block's part also at the block's `{`. What stands in brackets belongs to it.
        fileprivate func entryEnd(_ start: Int, _ error: Int, key: Bool = false, root: Bool = false, part: Bool = false) -> Int {
            var position = start
            var error = error
            while position < bytes.count {
                let next = bytes[position]
                if opensText(position) {
                    let (end, closed) = textEnd(position)
                    position = end
                    if !closed { error = min(error, position) }
                } else if isComment(position) {
                    position = lineEnd(position)
                } else if next == 91 || next == 40 || next == 123 {
                    if part && next == 123 && position >= error { return position }
                    position = ends[position] ?? position + 1
                } else {
                    if next == 93 || next == 41 || next == 125 {
                        if !root && !isStray(position) { return position }
                    } else if position >= error && (next == 10 || next == 13 || next == 44 && !key) {
                        return position
                    }
                    position += 1
                }
            }
            return position
        }

        fileprivate func lineEnd(_ start: Int) -> Int {
            var position = start
            while position < bytes.count && bytes[position] != 10 && bytes[position] != 13 { position += 1 }
            return position
        }

        private func isComment(_ position: Int) -> Bool { position + 1 < bytes.count && bytes[position] == 47 && bytes[position + 1] == 47 }

        // Whether a quoted text begins: a quote behind a letter or digit is an apostrophe or the end of a text whose quote is missing.
        fileprivate func opensText(_ position: Int) -> Bool {
            (bytes[position] == 39 || bytes[position] == 34) && (position == 0 || !GesDocumentReader.nameByte(bytes[position - 1]))
        }

        // The end of the quoted text at `position`. One without a second quote ends with its line, and so does one behind which no value
        // could end, over several lines or with an odd number of quotes, because its second quote is the first one of a later text.
        func textEnd(_ position: Int) -> (end: Int, closed: Bool) {
            let quote = bytes[position]
            var end = position + 1
            var line = -1
            var closed = false
            while end < bytes.count && !closed {
                let next = bytes[end]
                end += 1
                if line < 0 && (next == 10 || next == 13) { line = end - 1 }
                if next != quote { continue }
                if end < bytes.count && bytes[end] == quote { end += 1 } else { closed = true }
            }
            if closed && (end == bytes.count || Self.endsValue(bytes[end]) || line < 0 && !isOpenLine(end, quote)) { return (end, true) }
            return (line < 0 ? lineEnd(end) : line, false)
        }

        private static func endsValue(_ byte: UInt8) -> Bool {
            switch byte {
            case 32, 9, 10, 13, 44, 93, 41, 125, 123, 58, 47, 126: return true
            default: return false
            }
        }

        // Whether the rest of the line has an odd number of quotes.
        private func isOpenLine(_ position: Int, _ quote: UInt8) -> Bool {
            var open = false
            for byte in bytes[position..<lineEnd(position)] where byte == quote { open.toggle() }
            return open
        }

        // An open bracket with the closing one it waits for and the place behind it or behind the last one too many in it.
        private struct Open {
            let position: Int
            let close: UInt8
            var from: Int
        }

        // Finds the partner of every bracket outside texts and comments, and the text in which one lacks its partner.
        private func balance() {
            var open: [Open] = []
            var outside = 0
            var position = 0
            while position < bytes.count {
                let next = bytes[position]
                if opensText(position) {
                    position = textEnd(position).end
                } else if isComment(position) {
                    position = lineEnd(position)
                } else {
                    switch next {
                    case 91: open.append(Open(position: position, close: 93, from: position + 1))
                    case 40: open.append(Open(position: position, close: 41, from: position + 1))
                    case 123: open.append(Open(position: position, close: 125, from: position + 1))
                    case 93, 41, 125: close(position, &open, &outside)
                    case 10, 13: lines.append(position + 1)
                    default: break
                    }
                    position += 1
                }
            }
            for left in open { ends[left.position] = bytes.count }
            if let first = open.first { add(first.position, bytes.count, first.position) }
        }

        private func close(_ position: Int, _ open: inout [Open], _ outside: inout Int) {
            guard let partner = open.lastIndex(where: { $0.close == bytes[position] }) else {
                strays.insert(position)
                add(max(blockStart(), open.last?.from ?? outside), strayEnd(position), position)
                if open.isEmpty { outside = position + 1 } else { open[open.count - 1].from = position + 1 }
                return
            }
            if partner < open.count - 1 { add(open[partner + 1].position, position, open[partner + 1].position) }
            for left in open[(partner + 1)...] { ends[left.position] = position }
            ends[open[partner].position] = position + 1
            open.removeSubrange(partner...)
        }

        // Where the text ends that a closing bracket too many spoils: behind a value right behind it that lost its beginning, whose
        // parts commas may connect with it, at the end of the line or before the bracket that closes what stands around it.
        private func strayEnd(_ bracket: Int) -> Int {
            var position = bracket + 1
            if position == bytes.count || [32, 9, 44, 93, 41, 125].contains(bytes[position]) { return bracket }
            var depth = 0
            while position < bytes.count && bytes[position] != 10 && bytes[position] != 13 && !isComment(position) {
                if opensText(position) {
                    position = textEnd(position).end
                    continue
                }
                switch bytes[position] {
                case 91, 40, 123: depth += 1
                case 93, 41, 125:
                    depth -= 1
                    if depth < 0 { return position - 1 }
                default: break
                }
                position += 1
            }
            return position - 1
        }

        // Their brackets come in order, so a new one takes in the last ones it reaches.
        private func add(_ start: Int, _ end: Int, _ bracket: Int) {
            var (start, end, bracket) = (start, end, bracket)
            while let last = unbalanced.last, last.end + 1 >= start {
                (start, end, bracket) = (min(start, last.start), max(end, last.end), min(bracket, last.bracket))
                unbalanced.removeLast()
            }
            unbalanced.append(Unbalanced(start: start, end: end, bracket: bracket))
        }

        private func unbalancedIndex(before position: Int) -> Int? {
            var low = 0
            var high = unbalanced.count
            while low < high {
                let middle = (low + high) / 2
                if unbalanced[middle].start <= position { low = middle + 1 } else { high = middle }
            }
            return low == 0 ? nil : low - 1
        }

        private func unbalancedIndex(at position: Int) -> Int? {
            guard let index = unbalancedIndex(before: position), position <= unbalanced[index].end else { return nil }
            return index
        }

        fileprivate func isUnbalanced(at position: Int) -> Bool { unbalancedIndex(at: position) != nil }

        // Whether the last unbalanced text that begins at `position` or before it reaches `start`.
        fileprivate func isUnbalanced(from start: Int, to position: Int) -> Bool {
            guard let index = unbalancedIndex(before: position) else { return false }
            return unbalanced[index].end >= start
        }

        fileprivate func lineStart(_ position: Int) -> Int {
            var start = position
            while start > 0 && bytes[start - 1] != 10 && bytes[start - 1] != 13 { start -= 1 }
            return start
        }

        // Where the text may begin in which the partner of a closing bracket is missing: at the nearest line that its own may belong to
        // by the indentation, its own only where nothing is indented and no closing bracket begins it.
        private func blockStart() -> Int {
            var number = lines.count - 1
            var line = lines[number]
            let own = indentation(line)
            let first = bytes[line + own]
            let leads = first == 93 || first == 41 || first == 125
            if own == 0 && !leads { return line }
            while number > 0 {
                number -= 1
                line = lines[number]
                let indentation = indentation(line)
                if indentation < own || leads && indentation == own { break }
            }
            return line
        }

        // How far a line is indented; an empty one as far as nothing is.
        private func indentation(_ line: Int) -> Int {
            var position = line
            while position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) { position += 1 }
            return position == bytes.count || bytes[position] == 10 || bytes[position] == 13 ? .max : position - line
        }

        // Whether an entry begins like one of a Map: one word, quoted text or handle that a colon follows on its line.
        fileprivate func isKeyed(_ start: Int) -> Bool {
            var position = start
            if position == bytes.count { return false }
            if opensText(position) {
                position = textEnd(position).end
            } else if bytes[position] == 64, let handle = GesHandleLiteral.read(bytes, position) {
                position = handle.end
            } else {
                while position < bytes.count && !Self.endsKey(bytes[position]) { position += 1 }
                if position == start { return false }
            }
            while position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) { position += 1 }
            return position < bytes.count && bytes[position] == 58
        }

        private static func endsKey(_ byte: UInt8) -> Bool {
            switch byte {
            case 32, 9, 10, 13, 44, 58, 91, 93, 40, 41, 123, 125: return true
            default: return false
            }
        }
    }
}

extension GesDocumentReader {
    // The errors by place. The one that ended reading, such as a limit, comes last of those at its place.
    func errors() -> [GesDocumentDiagnostic] {
        if let error { recovery?.note(error) }
        return recovery?.errors ?? []
    }

    // Notes the error of an entry that began at `start` and goes on behind it: 1 when its container closes, 0 when another entry
    // follows, -1 where the first error ends reading and behind a limit. Behind a broken key the next line follows, behind anything
    // else what the entry's end separates. A `silent` error follows from another one. At the root `close` is 0.
    mutating func recover(_ start: Int, key: Bool, close: UInt8, open: Int, silent: Bool = false) -> Int {
        guard let recovery, let error, error.limitName == nil else { return -1 }
        self.error = nil
        // A body without a head belongs to an entry before it on the line that could not be read.
        let silent = silent || error.start < recovery.spoiltLine && isAt(error, 123)
        if !silent { recovery.report(error) }
        recovery.spoiltLine = recovery.lineEnd(error.start)
        if error.code == Code.unclosedBracket && error.start == open {
            position = bytes.count
            return 1
        }
        position = recovery.entryEnd(start, error.start, key: key && error.code != Code.duplicateKey, root: close == 0)
        while true {
            whitespace()
            if position == bytes.count {
                if close != 0 && !silent { recovery.report(diagnostic(Code.unclosedBracket, open)) }
                return 1
            }
            let next = bytes[position]
            if next == 44 {
                position += 1
            } else if next == 123 {
                // A body behind a broken head belongs to it, as no entry begins with one.
                position = recovery.ends[position] ?? position + 1
            } else {
                if close == 0 || next != 93 && next != 41 && next != 125 || recovery.isStray(position) { return 0 }
                // Another bracket closes a container around this one, whose own is missing.
                if next == close { position += 1 } else if !silent { recovery.report(diagnostic(Code.unclosedBracket, open)) }
                return 1
            }
        }
    }

    // Notes the error of a part of a block that began at `start` and goes on behind it; false where that is not possible.
    mutating func recoverPart(_ start: Int) -> Bool {
        guard let recovery, let error, error.limitName == nil else { return false }
        self.error = nil
        recovery.report(error)
        position = recovery.entryEnd(start, error.start, part: true)
        return true
    }

    // The same for an item of a List or body, which `failed` to read or has an error behind it.
    mutating func recoverItem(_ failed: Bool, _ items: inout ListItems, close: UInt8, open: Int) -> Int {
        guard let recovery else { return -1 }
        let index = items.offsets.count - 1
        let start = items.offsets[index]
        if failed { items.values.append(.error(start)) } else if !atExtraComma { items.values[index] = .error(start) }
        // An entry of a Map among the items tells only that the brackets hold both, which is one error.
        let keyed = recovery.isKeyed(start)
        let other = close == 93 && keyed
        if index > 0 && items.offsets[index - 1] >= recovery.lineStart(start) {
            // The label of a block stands behind its word or value, which then is no item, and anything else may be a part of the
            // block before it.
            switch items.values[index - 1] {
            case .name where keyed, .text where keyed: items.values[index - 1] = .error(items.offsets[index - 1])
            case .block: recovery.markBroken(items.offsets[index - 1])
            default: break
            }
        }
        // In a body it is most often a part of a block that failed before it.
        let next = recover(start, key: false, close: close, open: open, silent: keyed && items.broken)
        items.mixed = items.mixed || other
        items.broken = true
        return next
    }

    func unbalanced(at position: Int) -> Bool { recovery?.isUnbalanced(at: position) == true }

    func isKeyed(_ position: Int) -> Bool { recovery?.isKeyed(position) == true }

    // Puts an error node in the place of the last item where it stands in unbalanced text or is a block with such text, whose word may
    // be a key.
    func spoilItem(_ item: GesDocumentNode, _ items: inout ListItems) {
        let index = items.offsets.count - 1
        if isSpoilt(item, items.offsets[index]) { items.values[index] = .error(items.offsets[index]) }
    }

    private func isSpoilt(_ item: GesDocumentNode, _ start: Int) -> Bool {
        if unbalanced(at: start) { return true }
        guard case .block = item else { return false }
        return recovery?.isUnbalanced(from: start, to: position) == true
    }

    // Whether an item tells nothing of the List it stands in: an error node, or a block with an error that may be an entry of a Map,
    // as its word has a value and no colon.
    func tellsNothing(_ item: GesDocumentNode, at start: Int) -> Bool {
        if item.isError { return true }
        guard case .block(let block) = item, block.positional != nil, block.body == nil, let recovery else { return false }
        return item.holdsErrors(recovery.broken, at: start)
    }

    // Whether the error is a comma behind a separator, which leaves the entry before it as it is.
    var atExtraComma: Bool { error.map { isAt($0, 44) } ?? false }

    private func isAt(_ error: GesDocumentDiagnostic, _ token: UInt8) -> Bool { error.code == Code.unexpectedToken && error.start < bytes.count && bytes[error.start] == token }

    // What is left of an entry of a Map that gave something and has an error: its key, or nothing in unbalanced text, where it may
    // belong to another Map.
    func spoil(_ entries: inout MapEntries, _ count: Int, _ start: Int) {
        let last = entries.values.count - 1
        if last < count { return }
        if unbalanced(at: start) { entries.dropLast() } else { entries.values[last] = .error(entries.valueOffsets[last]) }
    }

    // The same for an entry without an error, which unbalanced text spoils all the same.
    func settle(_ entries: inout MapEntries, _ count: Int, _ start: Int) {
        if recovery != nil && entries.values.count > count && isSpoilt(entries.values[count], start) { spoil(&entries, count, start) }
    }

    // A body without a head may belong to any entry on its line, which then tell nothing.
    func spoilLine(_ entries: inout MapEntries) {
        guard let recovery, let error, isAt(error, 123) else { return }
        let line = recovery.lineStart(error.start)
        while let last = entries.keyOffsets.last, last >= line { entries.dropLast() }
    }

    // Notes a container from `open` to the position that may lack entries, when one of them failed to read or its text is unbalanced.
    func contained(_ open: Int, _ broken: Bool) {
        guard let recovery else { return }
        if broken || recovery.isUnbalanced(from: open, to: position) { recovery.markBroken(open) }
    }

    // Notes a message in whose arguments a part could not be read, as its node keeps no places of them.
    func markMessage(_ start: Int, _ arguments: [GesDocumentNode]) {
        guard let recovery else { return }
        if recovery.lastBroken > start || arguments.contains(where: { $0.isError }) { recovery.markBroken(start) }
    }
}
