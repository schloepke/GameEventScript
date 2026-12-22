// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

final class GesSubscriptionEntry {
    let signature: GesMessageSignature
    let requiredTags: [String], excludedTags: [String]
    /// The `|` groups of a script handler's `matching` clauses; nil for handlers without them and native subscriptions.
    let requiredTagAlternatives: [[String]]?
    let matchArguments: Bool
    let priority: Int
    let order: Int64, id: Int64
    let native: (any GesNativeMessageHandler)?
    let instance: GesProgramInstance?
    let address: Int
    // The ascending positions of the handler's `resolved` arguments, or nil.
    let resolvedArguments: [UInt16]?
    let dispatchSignature: String
    /// Whether the entry has no tag filter and so accepts any tags.
    let acceptsAllTags: Bool

    init(
        signature: GesMessageSignature,
        requiredTags: [String],
        requiredTagAlternatives: [[String]]? = nil,
        excludedTags: [String],
        matchArguments: Bool,
        priority: Int,
        order: Int64,
        id: Int64,
        native: (any GesNativeMessageHandler)?,
        instance: GesProgramInstance?,
        address: Int,
        resolvedArguments: [UInt16]? = nil
    ) {
        self.signature = signature
        self.requiredTags = requiredTags
        self.requiredTagAlternatives = requiredTagAlternatives
        self.excludedTags = excludedTags
        self.matchArguments = matchArguments
        self.priority = priority
        self.order = order
        self.id = id
        self.native = native
        self.instance = instance
        self.address = address
        self.resolvedArguments = resolvedArguments
        acceptsAllTags = requiredTags.isEmpty && excludedTags.isEmpty && requiredTagAlternatives == nil
        dispatchSignature = matchArguments ? signature.signatureId : signature.name + "(*)"
    }

    func matches(_ message: GameEventScriptMessage) -> Bool { acceptsAllTags || matches(NormalizedTags(tags: message.tags)) }

    // Whether the filters accept tags. Dispatch and GameEventScriptHost.wants share this rule; the generic probe is
    // specialized, so neither form allocates or dispatches dynamically.
    func matches<Tags: TagProbe>(_ tags: Tags) -> Bool {
        for tag in requiredTags where !tags.contains(tag) { return false }
        for tag in excludedTags where tags.contains(tag) { return false }
        guard let alternatives = requiredTagAlternatives else { return true }
        for group in alternatives where !group.contains(where: { tags.contains($0) }) { return false }
        return true
    }

    // Whether both entries filter tags identically.
    func hasSameTagFilter(_ other: GesSubscriptionEntry) -> Bool {
        requiredTags == other.requiredTags && excludedTags == other.excludedTags && requiredTagAlternatives == other.requiredTagAlternatives
    }

    static func precedes(_ left: GesSubscriptionEntry, _ right: GesSubscriptionEntry) -> Bool { left.priority != right.priority ? left.priority > right.priority : left.order < right.order }
}

extension GesSubscriptionEntry {
    // Answers whether a set of tags contains a normalized tag name.
    protocol TagProbe {
        func contains(_ normalizedTag: String) -> Bool
    }

    // Tags that are already normalized: those of a message or of GesMessageTags.
    struct NormalizedTags: TagProbe {
        let tags: [String]

        func contains(_ normalizedTag: String) -> Bool {
            for tag in tags where tag == normalizedTag { return true }
            return false
        }
    }

    // Tags as given, which GameEventScriptHost.wants has checked: each is compared by its normalized text in place.
    struct RawTags: TagProbe {
        let tags: [String]

        func contains(_ normalizedTag: String) -> Bool {
            for tag in tags where GameEventScriptMessage.tagNameEquals(tag, normalizedTag) { return true }
            return false
        }
    }
}
