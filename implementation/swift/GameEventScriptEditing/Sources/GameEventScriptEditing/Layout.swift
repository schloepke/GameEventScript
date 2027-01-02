// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// What a token means for the space around it and for the indentation.
enum GesLayoutKind {
    // A name, a literal or any other word. Between two of them a space stays, and none stays none.
    case word
    // A word such as `if` or `and`, which has a space before a bracket.
    case keyword
    // `else` of a script, which stands beside the brace of a block over several lines.
    case `else`
    // `when`, `otherwise`, `and`, `or` and `|`, before which a line that is too long breaks.
    case joint
    case `operator`
    // A sign before its operand, without a space behind it.
    case prefix
    case dot
    // A sign such as `²` or the `~` of a handle, which belongs to the word before it.
    case suffix
    case comma
    case colon
    case open
    case close
    case openBrace
    case closeBrace
    case comment

    var opens: Bool { self == .open || self == .openBrace }

    var closes: Bool { self == .close || self == .closeBrace }
}

// The rules for a token beside its kind.
struct GesLayoutFlags: OptionSet {
    let rawValue: UInt8

    // A statement, declaration, field or entry starts here. A line that starts otherwise goes on with the one before it.
    static let item = Self(rawValue: 1)
    // The head word of a block of a document, whose parts go on behind a comma.
    static let head = Self(rawValue: 2)
    // The space before it stays as it is, also where a rule says otherwise.
    static let keep = Self(rawValue: 4)
    // A long line may break inside this bracket, or before this joint.
    static let breaks = Self(rawValue: 8)
    // A comma that also parts entries between braces, as in a document.
    static let parts = Self(rawValue: 16)
    // `otherwise` of a choice or an operator such as `:select` behind what it works on. In a bracket it stands below the entry, not deeper.
    static let arm = Self(rawValue: 32)
}

// A token or comment of a source with the line breaks (at most two count) and the space that stand before it.
struct GesLayoutToken {
    var kind: GesLayoutKind
    let start: Int
    let end: Int
    var flags: GesLayoutFlags
    var breaks: UInt8
    let hasSpace: Bool
}

/// The settings of a layout; without a maximum no line is broken (specs/Layout.md#settings).
public struct GesLayoutOptions: Sendable {
    /// Whether tabs indent lines.
    public var usesTabs = false
    /// The columns of one level.
    public var indentSize = 4
    /// The columns of a tab.
    public var tabWidth = 4
    /// The scalars that a line may have, or nil.
    public var maximumLineLength: Int?
    /// What ends a line.
    public var lineEnd = "\n"
    /// Whether the last line ends too.
    public var endsWithLineBreak = true

    /// The settings of a script.
    public init() {}

    /// The settings of a kind of source: four columns of a level for scripts, two for the others.
    public static func defaults(of kind: GesSourceKind) -> GesLayoutOptions {
        var options = GesLayoutOptions()
        if kind != .script { (options.indentSize, options.tabWidth) = (2, 2) }
        return options
    }
}

// Lays the tokens of a source out anew (specs/Layout.md). It decides only about white space: what it writes between two tokens never
// depends on more than their kinds, what stood there, and the brackets around them.
final class GesLayout {
    // An open bracket: the indentation of the line that closes it, of what it holds, and of the item it holds now.
    private struct Frame {
        let isBrace: Bool
        let close: Int
        let content: Int
        var item: Int
        // Whether the item holds the head of a block, so that a name behind a comma goes on with it.
        var hasHead = false
        // Whether the item starts with a name and its colon.
        var hasLabel = false

        init(isBrace: Bool, close: Int, content: Int) {
            self.isBrace = isBrace
            self.close = close
            self.content = content
            item = close
        }
    }

    // A comment behind code, or one below it in its column.
    private struct Trailing {
        let token: Int
        var oldColumn: Int
        var oldEnd: Int
        let newEnd: Int
        // The lines without an empty one between them.
        let run: Int
        let isBelow: Bool
        var column = 0
        var isGrouped = false
    }

    private let bytes: [UInt8]
    private var tokens: [GesLayoutToken]
    private let options: GesLayoutOptions
    private let refused: Set<Int>
    private var frames = [Frame(isBrace: true, close: 0, content: 0)]
    private var indents: [Int]
    private var trailing: [Trailing] = []
    // Where each token starts in the result, and the breaks this layout made with the token that stands for the decision.
    private var starts: [Int]
    private var breaks: [Int: Int] = [:]

    init(_ bytes: [UInt8], _ tokens: [GesLayoutToken], _ options: GesLayoutOptions, _ refused: Set<Int>) {
        self.bytes = bytes
        self.tokens = tokens
        self.options = options
        self.refused = refused
        indents = Array(repeating: 0, count: tokens.count)
        starts = indents
    }

    func write() -> [UInt8] {
        join()
        var first = 0
        while first < tokens.count {
            var end = lineEnd(first)
            if let maximum = options.maximumLineLength { while isTooLong(first, end, maximum) && breakLine(first, end) { end = lineEnd(first) } }
            place(first, end)
            first = end
        }
        align()
        return text()
    }

    // The token at a place of the result.
    func token(at offset: Int) -> Int {
        var (low, high) = (0, starts.count)
        while low < high {
            let middle = (low + high) / 2
            if starts[middle] <= offset { low = middle + 1 } else { high = middle }
        }
        return max(low - 1, 0)
    }

    // The decision of the last break before a token or at it, else of the first one; nil without one.
    func decision(at token: Int) -> Int? {
        var decision: Int?
        for made in breaks.sorted(by: { $0.key < $1.key }) where made.key <= token || decision == nil { decision = made.value }
        return decision
    }

    private func lineEnd(_ first: Int) -> Int {
        var end = first + 1
        while end < tokens.count && tokens[end].breaks == 0 { end += 1 }
        return end
    }

    // Which line breaks go: those before the `{` of a block and before the `else` behind a block over several lines, and empty lines
    // at the start, behind an opening bracket and before a closing one.
    private func join() {
        var opened: [Int] = []
        var lastClosedSpans = false
        for index in tokens.indices {
            let token = tokens[index]
            let previous = index > 0 ? tokens[index - 1].kind : .comment
            if index == 0 {
                tokens[index].breaks = 0
            } else if token.breaks > 0
                && (token.kind == .openBrace && previous != .comment && previous != .openBrace && previous != .closeBrace && previous != .comma || token.kind == .else && previous == .closeBrace && lastClosedSpans)
            {
                tokens[index].breaks = 0
            } else if token.breaks == 2 && (previous.opens || token.kind.closes) {
                tokens[index].breaks = 1
            }
            if token.kind.opens {
                opened.append(index)
            } else if token.kind.closes, let open = opened.popLast() {
                lastClosedSpans = (open + 1...index).contains { tokens[$0].breaks > 0 }
            }
        }
    }

    // Whether the line of some tokens is longer than allowed, without a comment behind it.
    private func isTooLong(_ first: Int, _ end: Int, _ maximum: Int) -> Bool {
        if tokens[first].kind == .comment { return false }
        var width = indentation(first) * options.indentSize
        var index = first
        while index < end && tokens[index].kind != .comment {
            if index > first && hasSpace(index) { width += 1 }
            width = column(behind: tokens[index], from: width)
            if width > maximum { return true }
            index += 1
        }
        return false
    }

    // Breaks a line behind the commas of the bracket it stands in, else at its widest outermost bracket with a comma, each entry on a line
    // of its own, else before its joints, else at any bracket. False where nothing can be broken.
    private func breakLine(_ first: Int, _ end: Int) -> Bool {
        breakCommas(first, end) || breakBracket(first, end, withComma: true) || breakJoints(first, end) || breakBracket(first, end, withComma: false)
    }

    private func breakCommas(_ first: Int, _ end: Int) -> Bool {
        var (found, depth) = (false, 0)
        for index in first..<end - 1 {
            if tokens[index].kind.opens {
                depth += 1
            } else if tokens[index].kind.closes {
                depth -= 1
                // Behind the bracket of the line stand the parts of another one.
                if depth < 0 { break }
            } else if tokens[index].kind == .comma && depth == 0 && (!frames[frames.count - 1].isBrace || tokens[index].flags.contains(.parts)) {
                if setBreak(index + 1, first) { found = true }
            }
        }
        return found
    }

    private func breakBracket(_ first: Int, _ end: Int, withComma: Bool) -> Bool {
        var (open, close, start, depth, hasComma) = (-1, -1, -1, 0, false)
        for index in first..<end {
            if depth == 1 && tokens[index].kind == .comma { hasComma = true }
            if tokens[index].kind.opens {
                if depth == 0 { (start, hasComma) = (index, false) }
                depth += 1
            } else if tokens[index].kind.closes && depth > 0 {
                depth -= 1
                guard depth == 0 && tokens[start].flags.contains(.breaks) && (hasComma || !withComma) && index > start + 1 && !refused.contains(start + 1) else { continue }
                if open < 0 || width(start, index) > width(open, close) { (open, close) = (start, index) }
            }
        }
        if open < 0 { return false }
        let decision = open + 1
        _ = setBreak(decision, decision)
        _ = setBreak(close, decision)
        depth = 0
        for index in decision..<close {
            if tokens[index].kind.opens {
                depth += 1
            } else if tokens[index].kind.closes {
                depth -= 1
            } else if tokens[index].kind == .comma && depth == 0 && index + 1 < close {
                _ = setBreak(index + 1, decision)
            }
        }
        return true
    }

    // The scalars between two tokens of the source.
    private func width(_ first: Int, _ last: Int) -> Int {
        bytes[tokens[first].start..<tokens[last].start].reduce(0) { $1 & 0xC0 == 0x80 ? $0 : $1 >= 0xF0 ? $0 + 2 : $0 + 1 }
    }

    private func breakJoints(_ first: Int, _ end: Int) -> Bool {
        var (found, depth) = (false, 0)
        for index in first..<end {
            if index > first && depth == 0 && tokens[index].kind == .joint && tokens[index].flags.contains(.breaks) && setBreak(index, index) { found = true }
            if tokens[index].kind.opens {
                depth += 1
            } else if tokens[index].kind.closes && depth > 0 {
                depth -= 1
            }
        }
        return found
    }

    private func setBreak(_ index: Int, _ decision: Int) -> Bool {
        if tokens[index].kind == .comment || tokens[index].breaks > 0 || refused.contains(decision) { return false }
        tokens[index].breaks = 1
        breaks[index] = decision
        return true
    }

    // The indentation of a line that starts with a token.
    private func indentation(_ index: Int) -> Int {
        let frame = frames[frames.count - 1]
        switch tokens[index].kind {
        case .comment:
            // That of what follows, but inside the bracket that a closing one ends.
            var next = index + 1
            while next < tokens.count && tokens[next].kind == .comment { next += 1 }
            return next == tokens.count || tokens[next].kind.closes ? frame.content : indentation(next)
        case .close, .closeBrace: return frame.close
        case .else: return frame.item
        case .openBrace where !startsItem(index): return frame.item
        default: return startsItem(index) ? frame.content : frame.item + 1
        }
    }

    private func startsItem(_ index: Int) -> Bool {
        let frame = frames[frames.count - 1]
        if tokens[index].flags.contains(.item) || index == 0 || tokens[index].flags.contains(.arm) && !frame.isBrace && !frame.hasLabel { return true }
        var previous = index - 1
        while previous >= 0 && tokens[previous].kind == .comment { previous -= 1 }
        if previous < 0 { return true }
        if tokens[previous].kind == .comma { return (!frame.isBrace || tokens[previous].flags.contains(.parts)) && !frame.hasHead }
        return tokens[previous].kind.opens
    }

    // Gives a line its indentation and follows its brackets.
    private func place(_ first: Int, _ end: Int) {
        let indentation = indentation(first)
        indents[first] = indentation
        for index in first..<end {
            let token = tokens[index]
            if token.kind == .comment {
                if index > first {
                    addTrailing(index, first, isBelow: false)
                } else if let last = trailing.last, last.token == index - 1, token.breaks == 1 {
                    let column = oldColumn(token.start)
                    if column == last.oldColumn && column > indentation * options.indentSize { addTrailing(index, first, isBelow: true) }
                }
                continue
            }
            if token.kind.closes {
                if frames.count > 1 { frames.removeLast() }
                continue
            }
            let top = frames.count - 1
            if startsItem(index) {
                if index == first { frames[top].item = indentation }
                frames[top].hasHead = false
                frames[top].hasLabel = index + 1 < tokens.count && tokens[index + 1].kind == .colon
            }
            if token.flags.contains(.head) { frames[top].hasHead = true }
            if token.kind == .open {
                frames.append(Frame(isBrace: false, close: indentation, content: indentation + 1))
            } else if token.kind == .openBrace {
                frames.append(Frame(isBrace: true, close: frames[top].item, content: frames[top].item + 1))
            }
        }
    }

    private func addTrailing(_ index: Int, _ first: Int, isBelow: Bool) {
        var run = trailing.last?.run ?? 0
        if let last = trailing.last, (last.token + 1...index).contains(where: { tokens[$0].breaks == 2 }) { run += 1 }
        var width = 0
        if !isBelow {
            width = indents[first] * options.indentSize
            for token in first..<index {
                if token > first && hasSpace(token) { width += 1 }
                width = column(behind: tokens[token], from: width)
            }
        }
        trailing.append(Trailing(token: index, oldColumn: oldColumn(tokens[index].start), oldEnd: isBelow ? 0 : oldColumn(tokens[index - 1].end), newEnd: width, run: run, isBelow: isBelow))
    }

    // Comments in one column, with no empty line between them, keep one column, moved as far as the code before them grew. A comment that
    // misses their column by little joins them, and one that stands alone in a column of the source stays in it; any other one stands one
    // space behind its code. A move can bring a comment into a column, so this goes on until nothing moves.
    private func align() {
        for _ in 0..<8 {
            if !alignOnce() { return }
            for index in trailing.indices {
                trailing[index].oldColumn = trailing[index].column
                trailing[index].oldEnd = trailing[index].newEnd
                trailing[index].column = 0
                trailing[index].isGrouped = false
            }
        }
    }

    private func alignOnce() -> Bool {
        // The columns of the source with the new ones.
        var columns: [Int: Int] = [:]
        var first = 0
        while first < trailing.count {
            var end = first
            while end < trailing.count && trailing[end].run == trailing[first].run { end += 1 }
            for index in first..<end { alignGroup(index, end, &columns) }
            for index in first..<end where trailing[index].column == 0 {
                let single = trailing[index]
                if let near = trailing[first..<end].first(where: { $0.isGrouped && single.newEnd < $0.column && abs(single.oldColumn - $0.oldColumn) <= 2 }) { trailing[index].column = near.column }
            }
            first = end
        }
        var hasMoved = false
        for index in trailing.indices {
            var single = trailing[index]
            for distance in [0, -1, 1, -2, 2] where single.column == 0 {
                if let column = columns[single.oldColumn + distance], single.newEnd < column { single.column = column }
            }
            if single.column == 0 { single.column = single.newEnd + 1 }
            if single.column != single.oldColumn || single.newEnd != single.oldEnd && !single.isBelow { hasMoved = true }
            trailing[index] = single
        }
        return hasMoved
    }

    // Gives all comments up to an end that stand in the column of one their new column, if they are several and not each one space apart.
    private func alignGroup(_ first: Int, _ end: Int, _ columns: inout [Int: Int]) {
        if trailing[first].column > 0 { return }
        var (count, old, width, isApart, hasBelow) = (0, 0, 0, false, false)
        let column = trailing[first].oldColumn
        for comment in trailing[first..<end] where comment.oldColumn == column {
            count += 1
            if comment.isBelow {
                hasBelow = true
                continue
            }
            old = max(old, comment.oldEnd)
            width = max(width, comment.newEnd)
            if column > comment.oldEnd + 1 { isApart = true }
        }
        if count < 2 || !isApart && !hasBelow { return }
        let fresh = width + max(column - old, 1)
        if columns[column] == nil { columns[column] = fresh }
        for index in first..<end where trailing[index].oldColumn == column {
            trailing[index].column = fresh
            trailing[index].isGrouped = true
        }
    }

    private func text() -> [UInt8] {
        var result: [UInt8] = []
        result.reserveCapacity(bytes.count + bytes.count / 16)
        result += bytes[..<GesTextBytes.start(bytes)]
        let lineEnd = Array(options.lineEnd.utf8)
        var next = 0
        var width = 0
        for (index, token) in tokens.enumerated() {
            if index > 0 { for _ in 0..<token.breaks { result += lineEnd } }
            let isTrailing = next < trailing.count && trailing[next].token == index
            if index == 0 || token.breaks > 0 {
                width = isTrailing ? 0 : indents[index] * options.indentSize
                let tabs = !isTrailing && options.usesTabs ? width / options.tabWidth : 0
                result += repeatElement(9, count: tabs)
                result += repeatElement(32, count: width - tabs * options.tabWidth)
            }
            if isTrailing {
                result += repeatElement(32, count: trailing[next].column - width)
                next += 1
            } else if index > 0 && token.breaks == 0 && hasSpace(index) {
                result.append(32)
                width += 1
            }
            starts[index] = result.count
            result += bytes[token.start..<token.end]
            width = column(behind: token, from: width)
        }
        if !tokens.isEmpty && options.endsWithLineBreak { result += lineEnd }
        return result
    }

    // Whether a space stands before a token that follows another on its line.
    private func hasSpace(_ index: Int) -> Bool {
        let token = tokens[index]
        let (left, right) = (tokens[index - 1].kind, token.kind)
        if token.flags.contains(.keep) && left != .open && left != .comma && right != .close && right != .comma { return token.hasSpace }
        if left == .open || right == .close || right == .comma || right == .colon { return false }
        if left == .openBrace && right == .closeBrace { return false }
        if left == .comma || left == .colon || left == .openBrace || right == .closeBrace || right == .comment { return true }
        if left == .dot || left == .prefix || right == .dot || right == .suffix { return false }
        if right == .openBrace || left == .closeBrace { return true }
        if left == .operator || left == .joint || left == .keyword || left == .else || right == .operator || right == .joint { return true }
        // A word behind a bracket, and a type or an operator such as `:select` behind any other word.
        if (right == .word || right == .keyword) && (left == .close || bytes[token.start] == 58) { return true }
        return token.hasSpace
    }

    // The column behind a token that starts at a column; a text over several lines starts anew.
    private func column(behind token: GesLayoutToken, from column: Int) -> Int {
        var column = column
        bytes.withUnsafeBufferPointer { bytes in
            for index in token.start..<token.end {
                if GesTextBytes.isLineBreak(bytes[index]) { column = 0 } else if bytes[index] & 0xC0 != 0x80 { column += 1 }
            }
        }
        return column
    }

    // The column of a place of the source, its tabs as wide as those of the result.
    private func oldColumn(_ offset: Int) -> Int {
        var start = GesTextBytes.lineStart(bytes, offset)
        if start == 0 { start = GesTextBytes.start(bytes) }
        var column = 0
        for byte in bytes[start..<offset] {
            if byte == 9 { column += options.tabWidth - column % options.tabWidth } else if byte & 0xC0 != 0x80 { column += 1 }
        }
        return column
    }
}
