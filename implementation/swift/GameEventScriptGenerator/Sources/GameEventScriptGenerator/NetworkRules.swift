// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime

/// A party value of a network as generated code holds it (specs/Schemas.md#generated-party-values): absent until set, so
/// every member is optional. A handle holds its identity, a closed Tag its tag, a number its value in the declared unit and
/// a Percentage its ratio.
struct GesPartyPlan {
    var name: String
    var kind: GesSchemaTypeKind
    /// The handle type of a handle value, without `@`.
    var handle: String
    /// The closed set of a Tag value, in declared order.
    var tags: [String]
    /// A number: whether it is whole, its unit and its declared range, unbounded without one.
    var integer: Bool
    var unit: GesQuantityUnit
    var lower: Double
    var upper: Double

    init(_ party: (name: String, kind: GesSchemaTypeKind, handle: String, tags: [String], isInteger: Bool, unit: GesQuantityUnit, lower: Double, upper: Double)) {
        name = party.name
        kind = party.kind
        handle = party.handle
        tags = party.tags
        integer = party.isInteger
        unit = party.unit
        lower = party.lower
        upper = party.upper
    }

    /// Whether TypeScript holds a whole number as a bigint: without a range or beyond ±(2^53 − 1), as wire records do.
    var big: Bool {
        integer && (lower.isInfinite || upper.isInfinite || Swift.abs(lower) > 9_007_199_254_740_991 || Swift.abs(upper) > 9_007_199_254_740_991)
    }

    var isNumber: Bool { kind == .number || kind == .quantity || kind == .percentage }

    /// The party values of a network in declared order.
    static func of(_ network: GesLayoutNetwork) -> [GesPartyPlan] { network.partyPlans }

    /// How a rule reads the value: an optional member of the party values, with the declared range of a number.
    func reach(_ text: String, typescript: Bool) -> GesComputedReach {
        let reach = GesComputedReach(text: text)
        reach.nullable = true
        reach.integer = integer
        reach.big = typescript && big
        if isNumber {
            reach.lower = lower
            reach.upper = upper
        }
        return reach
    }
}

/// A visibility rule that generated code tests (specs/Schemas.md#generated-visibility-rules): the owned handle type, the
/// state record the generation holds, and the function's name.
struct GesRulePlan {
    let owner: GesLayoutOwner
    let rule: GesSchemaComputedFieldInfo
    let handle: String
    let state: GesPlanType

    /// `Is<Type>Visible` in C#, camelCase in Swift and TypeScript; a projection among several views adds `As<Projection>`.
    static func function(_ owner: GesLayoutOwner, camel: Bool) -> String { (camel ? "is" : "Is") + owner.handle + (owner.view.isEmpty ? "" : "As" + owner.view) + "Visible" }

    /// What the rule's expression reads: the state record, `self` and each party value as a member of the party values that the
    /// language spells with `member`.
    func computed(_ parties: [GesPartyPlan], _ stateType: String, _ member: (String) -> String, camel: Bool, typescript: Bool, _ type: String) -> GesComputedRule {
        let computed = GesComputedRule(rule: rule)
        computed.owner = state.name
        computed.stateType = stateType
        computed.function = Self.function(owner, camel: camel)
        computed.holder = type
        for party in parties { computed.parties[party.name] = party.reach("party." + member(party.name), typescript: typescript) }
        return computed
    }

    /// The rules of a network whose state the generation holds as a record: a state that is no root and that no root reaches
    /// has no record, and a packed state is a model type, so neither gets a function.
    static func of(_ layout: GesSchemaLayout, _ network: GesLayoutNetwork, _ types: [GesPlanType]) -> [GesRulePlan] {
        var plans: [GesRulePlan] = []
        for owner in network.owners {
            guard let rule = owner.visibility else { continue }
            guard let handle = layout.handles.first(where: { $0.name == owner.handle }), !handle.state.isEmpty else { continue }
            guard let state = types.first(where: { !$0.isItem && $0.kind == .schema && $0.name == handle.state && $0.layout.packedWidth == 0 }) else { continue }
            plans.append(GesRulePlan(owner: owner, rule: rule, handle: owner.handle, state: state))
        }
        return plans
    }

    /// The rules of every network of the layout.
    static func all(_ layout: GesSchemaLayout, _ types: [GesPlanType]) -> [GesRulePlan] { layout.networks.flatMap { of(layout, $0, types) } }

    /// Whether the typed ends of a network set the party values: every end of a network with party values does, since the
    /// rules and resolvers of any store its side owns read them.
    static func setsParty(_ network: GesLayoutNetwork) -> Bool { !network.parties.isEmpty }
}
