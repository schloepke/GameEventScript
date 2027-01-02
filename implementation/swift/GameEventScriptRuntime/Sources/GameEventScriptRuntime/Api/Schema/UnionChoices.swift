// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The alternative that held for each union of several while a document or value was checked, as a tree of the places in it, so
// that converting the checked value takes the alternatives the check chose. A node is one exact place: a field or named part, a
// List element by its index or a handle Map entry by the canonical text of its key. Only places a check asks for have a node, so
// whatever lies below a place without one chose nothing.
final class GesUnionChoices {
    // The alternative of one union at a place; several unions may stand at one place, as a dependent type selects another one.
    final class Choice {
        // The place owns its choices, and whoever keeps a choice keeps the root.
        unowned let place: GesUnionChoices
        let alternatives: [GesResolvedType]
        // Nil when an alternative around the union failed and took the choice back.
        var alternative: GesResolvedType?

        init(_ place: GesUnionChoices, _ alternatives: [GesResolvedType]) {
            self.place = place
            self.alternatives = alternatives
        }

        func isOf(_ others: [GesResolvedType]) -> Bool { alternatives.count == others.count && alternatives.indices.allSatisfy { alternatives[$0] === others[$0] } }
    }

    private enum Step {
        case root
        case field(String)
        case element(Int)
        case entry(String)
    }

    // Nil for the checked value itself. A place keeps those below it, so the root keeps all.
    private unowned let outer: GesUnionChoices?
    private let step: Step
    private var choices: [Choice] = []
    private var parts: [(name: String, place: GesUnionChoices)] = []
    private var elements: [GesUnionChoices?] = []
    private var entries: [String: GesUnionChoices] = [:]

    init() {
        outer = nil
        step = .root
    }

    private init(_ outer: GesUnionChoices, _ step: Step) {
        self.outer = outer
        self.step = step
    }

    func findField(_ name: String) -> GesUnionChoices? {
        for index in parts.indices where GesText.scalarEqual(parts[index].name, name) { return parts[index].place }
        return nil
    }

    func field(_ name: String) -> GesUnionChoices {
        if let known = findField(name) { return known }
        let place = GesUnionChoices(self, .field(name))
        parts.append((name, place))
        return place
    }

    func findElement(_ index: Int) -> GesUnionChoices? { index < elements.count ? elements[index] : nil }

    func element(_ index: Int) -> GesUnionChoices {
        if let known = findElement(index) { return known }
        while elements.count <= index { elements.append(nil) }
        let place = GesUnionChoices(self, .element(index))
        elements[index] = place
        return place
    }

    func findEntry(_ key: GesHandle) -> GesUnionChoices? { entries.isEmpty ? nil : entries[key.description] }

    func entry(_ key: String) -> GesUnionChoices {
        if let known = entries[key] { return known }
        let place = GesUnionChoices(self, .entry(key))
        entries[key] = place
        return place
    }

    // The alternative a union chose here, or nil.
    func chosen(_ alternatives: [GesResolvedType]) -> GesResolvedType? {
        for index in choices.indices where choices[index].isOf(alternatives) { return choices[index].alternative }
        return nil
    }

    // The choice of a union here, without an alternative until one is set.
    func choice(of alternatives: [GesResolvedType]) -> Choice {
        for index in choices.indices where choices[index].isOf(alternatives) { return choices[index] }
        let choice = Choice(self, alternatives)
        choices.append(choice)
        return choice
    }

    // The place below `to` that this one is below `from`.
    func moved(from: GesUnionChoices, to: GesUnionChoices) -> GesUnionChoices {
        if self === from { return to }
        let outer = self.outer!.moved(from: from, to: to)
        switch step {
        case .root: return outer
        case .field(let name): return outer.field(name)
        case .element(let index): return outer.element(index)
        case .entry(let key): return outer.entry(key)
        }
    }
}
