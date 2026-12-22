// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GameEventScriptHost {
    /// Answers whether a current registration could take a message of `name` with `tags`, by the name and tag rules of
    /// dispatch, without building or receiving the message.
    ///
    /// Arguments, argument labels, queue capacity, refs and `resolved` arguments are not considered, so `true` promises
    /// nothing; after `false`, `receive(_:)` refuses every message of that name and those tags until `handlerRevision`
    /// changes. Deliveries already captured for a detached instance do not count. A normalized name with checked tags
    /// allocates nothing; the first call after `handlerRevision` changed rebuilds an index. See
    /// specs/HostRuntime.md#message-semantics.
    ///
    /// - Parameters:
    ///   - name: The message name; surrounding ASCII spaces and tabs are removed as message construction does.
    ///   - tags: The checked delivery tags of the message.
    /// - Returns: `true` when the host is ready and a handler or native subscription of that name, exact or by name, or an
    ///   `undeliverable` registration accepts the tags by its `matching`, `|` and `without` filters; `false` otherwise, also
    ///   for an empty name and the system endpoints `initialization` and `undeliverable`.
    /// - Throws: `GesMessageError.invalidName` when `name` is not a message name, as message construction rejects it, also
    ///   when the host is not ready.
    public func wants(_ name: String, tags: GesMessageTags) throws(GesMessageError) -> Bool {
        let normalized = try Self.wantedName(name)
        return wants(normalized, GesSubscriptionEntry.NormalizedTags(tags: tags))
    }

    /// Answers `wants(_:tags:)` for tags as given, with or without a leading `#`, checked as `GesMessageTags.init(_:)`
    /// checks them but without allocating.
    ///
    /// Every tag is checked before the answer, also when the host is not ready; empty tags are skipped.
    ///
    /// - Parameters:
    ///   - name: The message name; surrounding ASCII spaces and tabs are removed as message construction does.
    ///   - tags: The tag names or tag literals; none by default.
    /// - Returns: The answer of `wants(_:tags:)` for the normalized tags.
    /// - Throws: `GesMessageError.invalidName` when `name` is not a message name, or `GesMessageError.invalidTag` when a tag
    ///   is not a portable lowercase tag name after normalization.
    public func wants(_ name: String, tags: [String] = []) throws(GesMessageError) -> Bool {
        let normalized = try Self.wantedName(name)
        return wants(normalized, try GesSubscriptionEntry.RawTags(tags))
    }

    /// Answers `wants(_:tags:)` for a message whose only delivery tag is `tag`, without allocating.
    ///
    /// - Parameters:
    ///   - name: The message name; surrounding ASCII spaces and tabs are removed as message construction does.
    ///   - tag: The checked name of the tag.
    /// - Returns: The answer of `wants(_:tags:)` for that tag.
    /// - Throws: `GesMessageError.invalidName` when `name` is not a message name.
    public func wants(_ name: String, tag: GesTagName) throws(GesMessageError) -> Bool { wants(try Self.wantedName(name), GesSubscriptionEntry.SingleTag(tag: tag)) }

    // Normalizes a message name as GesMessageSignature.normalizeMessageName does; an already normalized name is returned
    // as given, without allocating.
    private static func wantedName(_ name: String) throws(GesMessageError) -> String {
        let bytes = name.utf8
        if let first = bytes.first, let last = bytes.last, first == 32 || first == 9 || last == 32 || last == 9 {
            return try wantedName(GesMessageNames.trim(name))
        }
        if name.isEmpty || GesNames.systemEndpoint(name) || GesText.isUpperName(name) { return name }
        throw .invalidName
    }

    private func wants<Tags: GesSubscriptionEntry.TagProbe>(_ name: String, _ tags: Tags) -> Bool {
        if !isReady || name.isEmpty || GesNames.systemEndpoint(name) { return false }
        if wantsRevision != handlerRevision { rebuildWants() }
        if let undeliverable = undeliverableWants, undeliverable.acceptsAll { return true }
        if let entry = wantsIndex[name], entry.accepts(tags) { return true }
        if let undeliverable = undeliverableWants { return undeliverable.accepts(tags) }
        return false
    }

    private func rebuildWants() {
        wantsIndex.removeAll(keepingCapacity: true)
        for entries in exact.values { addWants(entries) }
        for entries in byName.values { addWants(entries) }
        undeliverableWants = wantsIndex["undeliverable"]
        wantsRevision = handlerRevision
    }

    private func addWants(_ entries: ContiguousArray<GesSubscriptionEntry>) {
        for entry in entries {
            let name = entry.signature.name
            if let want = wantsIndex[name] {
                want.add(entry)
            } else {
                let want = GesWantEntry()
                want.add(entry)
                wantsIndex[name] = want
            }
        }
    }

    // The registrations of one message name: whether one of them takes any tags, else the distinct tag filters.
    final class GesWantEntry {
        private var filtered: ContiguousArray<GesSubscriptionEntry> = []
        private(set) var acceptsAll = false

        func add(_ entry: GesSubscriptionEntry) {
            if acceptsAll { return }
            if entry.acceptsAllTags {
                acceptsAll = true
                filtered.removeAll()
                return
            }
            for existing in filtered where existing.hasSameTagFilter(entry) { return }
            filtered.append(entry)
        }

        func accepts<Tags: GesSubscriptionEntry.TagProbe>(_ tags: Tags) -> Bool {
            if acceptsAll { return true }
            for entry in filtered where entry.matches(tags) { return true }
            return false
        }
    }
}
