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
    let index: Int
    // The steps after the first; nil without one.
    let rest: [GesChangePathStep]?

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

    var endsInElement: Bool { (rest.map { $0.last!.index } ?? index) > 0 }

    // The position of the step the base is taken of (specs/HostRuntime.md#change-bases): the first with an index, else the last.
    var baseStep: Int {
        guard let rest, index == 0 else { return 0 }
        return (rest.firstIndex { $0.index > 0 } ?? rest.count - 1) + 1
    }

    // Whether the path goes on below a List element, whose base then covers the whole element.
    var isBelowElement: Bool { rest.map { baseStep < $0.count } ?? false }

    func step(_ position: Int) -> GesChangePathStep { position == 0 ? GesChangePathStep(name: name!, index: index) : rest![position - 1] }

    // Reads the one spelling of a path; nil for any other text. Stops at the first part too many, whatever the text's length.
    static func parse(_ text: String) -> GesChangePath? {
        var text = text
        return text.withUTF8 { parse($0) }
    }

    private static func parse(_ text: UnsafeBufferPointer<UInt8>) -> GesChangePath? {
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
                while at < text.count && text[at] >= UInt8(ascii: "0") && text[at] <= UInt8(ascii: "9") && index <= Int(Int32.max) {
                    index = index * 10 + Int(text[at] - UInt8(ascii: "0"))
                    at += 1
                }
                parts += 1
                if parts > maxParts || index == 0 || index > Int(Int32.max) || text[digits] == UInt8(ascii: "0") || at == text.count || text[at] != UInt8(ascii: "]") { return nil }
                at += 1
            }

            let step = GesChangePathStep(name: name, index: index)
            if first == nil { first = step } else { rest = (rest ?? []) + [step] }
            if at == text.count { return GesChangePath(name: first!.name, index: first!.index, rest: rest) }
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
