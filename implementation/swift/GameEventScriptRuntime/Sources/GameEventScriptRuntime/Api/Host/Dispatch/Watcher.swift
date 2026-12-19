// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What a deferred send watches: one entry, the parts of one root, a whole store or one transaction.
enum GesWatchMode {
    case entry
    case parts
    case store
    case transaction
}

/// One `emit|publish on … of` of a sending instance (specs/HostRuntime.md#deferred-sends). The host keeps it in setup
/// order while it watches; a named one stays registered under the instance and the name until its last firing starts
/// dispatch, it is cancelled or replaced, or its instance detaches.
final class GesWatcher {
    let instance: GesProgramInstance
    // The Text name or the handle that names the send, or nil for an unnamed send.
    let name: GesValue?
    let publish: Bool
    let message: GameEventScriptMessage
    /// The initializing instance that set the send up, whose failure abandons its firings.
    let owner: GesProgramInstance?
    let condition: GesWatchCondition
    let every: Bool
    let mode: GesWatchMode
    let typeName: String
    /// The watched handle: the entry, the root's partless handle, or the transaction; nil for a whole store.
    let key: GesHandle?
    /// The message argument the entry that fired replaces, or -1.
    let boundIndex: Int
    /// The internal store whose commits fire the send, or nil for a transaction or a type the host does not store.
    let store: GesInternalStore?
    /// The view of a cached type with several views whose changes fire the send, empty for the full state; nil for a type
    /// without several views (specs/HostRuntime.md#several-views). The bound entry then carries the watched projection.
    let sharedView: String?
    let projection: String
    /// A filtered projection the send watches through: its conditions follow membership (specs/HostRuntime.md#deferred-sends).
    let view: GesSchema?
    /// Whether the watched entry passed the view's rules at the last look.
    var member = false
    /// For a store, the members at the last look.
    var members: Set<GesHandle>?
    /// Whether the host's name registry still maps the instance and name to this send.
    var registered = false
    /// Whether the send still waits for events.
    var watching = false
    /// The queued firings that have not started dispatch, by the entry that fired them.
    var pending: [(key: GesHandle, id: Int64)] = []

    init(
        instance: GesProgramInstance,
        name: GesValue?,
        publish: Bool,
        message: GameEventScriptMessage,
        owner: GesProgramInstance?,
        condition: GesWatchCondition,
        every: Bool,
        mode: GesWatchMode,
        typeName: String,
        key: GesHandle?,
        boundIndex: Int,
        store: GesInternalStore?,
        view: GesSchema? = nil,
        sharedView: String? = nil,
        projection: String = ""
    ) {
        self.instance = instance
        self.name = name
        self.publish = publish
        self.message = message
        self.owner = owner
        self.condition = condition
        self.every = every
        self.mode = mode
        self.typeName = typeName
        self.key = key
        self.boundIndex = boundIndex
        self.store = store
        self.view = view
        self.sharedView = sharedView
        self.projection = projection
    }
}
