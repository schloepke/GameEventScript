// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

final class GesSubscriptionEntry {
    let signature: GesMessageSignature
    let requiredTags: [GesTagName], excludedTags: [GesTagName]
    /// The `|` groups of a script handler's `matching` clauses; nil for handlers without them and native subscriptions.
    let requiredTagAlternatives: [[GesTagName]]?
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
        requiredTags: [GesTagName],
        requiredTagAlternatives: [[GesTagName]]? = nil,
        excludedTags: [GesTagName],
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

    func matches(_ message: GameEventScriptMessage) -> Bool { acceptsAllTags || matches(NormalizedTags(tags: message.checkedTags)) }

    // Whether the filters accept tags. Dispatch and GameEventScriptHost.wants share this rule; the generic probe is
    // specialized, so neither form allocates or dispatches dynamically.
    func matches<Tags: TagProbe>(_ tags: Tags) -> Bool {
        for index in requiredTags.indices where !tags.contains(requiredTags[index]) { return false }
        for index in excludedTags.indices where tags.contains(excludedTags[index]) { return false }
        guard let alternatives = requiredTagAlternatives else { return true }
        for group in alternatives where !group.contains(where: tags.contains) { return false }
        return true
    }

    // Whether both entries filter tags identically.
    func hasSameTagFilter(_ other: GesSubscriptionEntry) -> Bool {
        requiredTags == other.requiredTags && excludedTags == other.excludedTags && requiredTagAlternatives == other.requiredTagAlternatives
    }

    // Whether the host keeps both in the same list: by signature or, for one that takes any arguments, by message name.
    func sharesRegistration(_ other: GesSubscriptionEntry) -> Bool {
        matchArguments == other.matchArguments && (matchArguments ? GesText.scalarEqual(signature.signatureId, other.signature.signatureId) : GesText.scalarEqual(signature.name, other.signature.name))
    }

    static func precedes(_ left: GesSubscriptionEntry, _ right: GesSubscriptionEntry) -> Bool { left.priority != right.priority ? left.priority > right.priority : left.order < right.order }
}

extension GesSubscriptionEntry {
    // Answers whether a set of tags contains a tag name.
    protocol TagProbe {
        func contains(_ name: GesTagName) -> Bool
    }

    // Tags that are already checked: those of a message or of GesMessageTags.
    struct NormalizedTags: TagProbe {
        let tags: GesMessageTags

        @inline(__always)
        func contains(_ name: GesTagName) -> Bool { tags.contains(name) }
    }

    // One checked tag.
    struct SingleTag: TagProbe {
        let tag: GesTagName

        func contains(_ name: GesTagName) -> Bool { tag == name }
    }

    // Tags as given, all checked when the probe is made. The words of the first ones are kept; every other comparison takes
    // the normalized text in place.
    struct RawTags: TagProbe {
        private let tags: [String]
        private var words = GesTagWords()
        private var isComplete = true

        init(_ tags: [String]) throws(GesMessageError) {
            self.tags = tags
            var count = 0
            for tag in tags {
                let word = try GameEventScriptMessage.checkTagName(tag)
                if word == GesNameWord.none { continue }
                if count == GesTagWords.count { isComplete = false } else { words.append(word) }
                count = min(count + 1, GesTagWords.count)
            }
        }

        func contains(_ name: GesTagName) -> Bool {
            if words.contains(name.word) {
                if GesNameWord.isPacked(name.word) { return true }
            } else if isComplete {
                return false
            }
            let text = name.text
            for tag in tags where GameEventScriptMessage.tagNameEquals(tag, text) { return true }
            return false
        }
    }
}
