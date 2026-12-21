// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// One step of a change path: a field and, with an index, one element of its List.
struct GesChangePathStep: Equatable, Sendable {
    let name: String
    let index: Int
}

// The place in an entry's state that a change operation names (specs/HostRuntime.md#change-paths), parsed. The first step is
// held inline, so the path of a field or of one of its elements allocates nothing and its text is built only when it is read.
struct GesChangePath: Equatable, Sendable {
    // The most names and indices of a path, counted alone.
    static let maxParts = 16

    // The path of the whole entry.
    static let entry = GesChangePath(name: nil, index: 0, rest: nil)

    // The top-level field; nil for the whole entry.
    let name: String?
    // The one-based element of the top-level field; 0 without one.
    private(set) var index: Int
    // The steps after the first; nil without one.
    private(set) var rest: [GesChangePathStep]?

    private init(name: String?, index: Int, rest: [GesChangePathStep]?) {
        self.name = name
        self.index = index
        self.rest = rest
    }

    // The path of a field the schema declares, or with a one-based index of one of its elements.
    init(_ name: String, _ index: Int = 0) {
        self.init(name: name, index: index, rest: nil)
    }

    var isEntry: Bool { name == nil }

    // Whether the path goes on below a top-level field or its element.
    var isNested: Bool { rest != nil }

    // The position of the last step.
    var lastStep: Int { rest?.count ?? 0 }

    var endsInElement: Bool { (rest.map { $0.last!.index } ?? index) > 0 }

    // The position of the step the base is taken of (specs/HostRuntime.md#change-bases): the first with an index, else the last.
    var baseStep: Int {
        guard let rest, index == 0 else { return 0 }
        return (rest.firstIndex { $0.index > 0 } ?? rest.count - 1) + 1
    }

    // Whether the path goes on below a List element, whose base then covers the whole element.
    var isBelowElement: Bool { rest.map { baseStep < $0.count } ?? false }

    // The path cut after its first index, whose value the base covers (specs/HostRuntime.md#change-bases).
    var basePath: GesChangePath { isBelowElement ? GesChangePath(name: name, index: index, rest: baseStep == 0 ? nil : Array(rest![..<baseStep])) : self }

    // Whether the place is at or above the base path of another one, so that replacing it replaces all that the other's base
    // covers. A place without an index on its last step holds every element of its List.
    func covers(_ other: GesChangePath) -> Bool {
        if isEntry { return true }
        if other.isEntry || lastStep > other.baseStep { return false }
        for position in 0...lastStep {
            let step = step(position)
            let covered = other.step(position)
            if !GesText.scalarEqual(step.name, covered.name) || (step.index != covered.index && (step.index > 0 || position < lastStep)) { return false }
        }
        return true
    }

    // The leading parts, names and indices counted alone, that the path shares with a place in the state.
    func sharedParts(_ place: [GesChangePathStep]) -> Int {
        var parts = 0
        var position = 0
        while !isEntry && position <= lastStep && position < place.count {
            let step = step(position)
            if !GesText.scalarEqual(step.name, place[position].name) { break }
            parts += 1
            if step.index != place[position].index { break }
            if step.index > 0 { parts += 1 }
            position += 1
        }
        return parts
    }

    // Gives a template its indexes in the order of the path; false when `next` has none.
    mutating func fill(_ next: () -> Int?) -> Bool {
        if index > 0 {
            guard let first = next() else { return false }
            index = first
        }
        for position in 0..<lastStep where rest![position].index > 0 {
            guard let element = next() else { return false }
            rest![position] = GesChangePathStep(name: rest![position].name, index: element)
        }
        return true
    }

    func step(_ position: Int) -> GesChangePathStep { position == 0 ? GesChangePathStep(name: name!, index: index) : rest![position - 1] }

    // Reads the one spelling of a path; nil for any other text. Stops at the first part too many, whatever the text's length.
    static func parse(_ text: String) -> GesChangePath? {
        var text = text
        return text.withUTF8 { parse($0, template: false)?.path }
    }

    // Reads the path of a verb in a Program (specs/Bytecode.md#transactions), which spells each index `[]`; the returned path
    // holds 1 at its place. Nil for any other text.
    static func parseTemplate(_ text: String) -> (path: GesChangePath, indexes: Int)? {
        var text = text
        return text.withUTF8 { parse($0, template: true) }
    }

    private static func parse(_ text: UnsafeBufferPointer<UInt8>, template: Bool) -> (path: GesChangePath, indexes: Int)? {
        var indexes = 0
        var first: GesChangePathStep?
        var rest: [GesChangePathStep]?
        var parts = 0
        var at = 0
        while true {
            let start = at
            while at < text.count && text[at] != UInt8(ascii: ".") && text[at] != UInt8(ascii: "[") { at += 1 }
            parts += 1
            if parts > maxParts { return nil }
            let name = String(decoding: text[start..<at], as: UTF8.self)
            if !GesText.isLowerName(name) { return nil }
            var index = 0
            if at < text.count && text[at] == UInt8(ascii: "[") {
                at += 1
                let digits = at
                if template {
                    index = 1
                    indexes += 1
                }
                while !template && at < text.count && text[at] >= UInt8(ascii: "0") && text[at] <= UInt8(ascii: "9") && index <= Int(Int32.max) {
                    index = index * 10 + Int(text[at] - UInt8(ascii: "0"))
                    at += 1
                }
                parts += 1
                if parts > maxParts || index == 0 || index > Int(Int32.max) || !template && text[digits] == UInt8(ascii: "0") || at == text.count || text[at] != UInt8(ascii: "]") { return nil }
                at += 1
            }

            let step = GesChangePathStep(name: name, index: index)
            if first == nil { first = step } else { rest = (rest ?? []) + [step] }
            if at == text.count { return (GesChangePath(name: first!.name, index: first!.index, rest: rest), indexes) }
            if text[at] != UInt8(ascii: ".") { return nil }
            at += 1
        }
    }

    // The path's text; nil for the whole entry.
    var text: String? {
        if name == nil || (rest == nil && index == 0) { return name }
        var text = ""
        Self.append(&text, step(0))
        for step in rest ?? [] {
            text.append(".")
            Self.append(&text, step)
        }
        return text
    }

    private static func append(_ text: inout String, _ step: GesChangePathStep) {
        text.append(step.name)
        if step.index > 0 { text.append("[\(step.index)]") }
    }
}
