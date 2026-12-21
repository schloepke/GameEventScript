// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What a commit did to one entry of a watched store.
enum GesStoreEventKind: UInt8 {
    case insert
    case change
    case remove
}

/// One entry a commit inserted, changed or removed in a store with watchers.
struct GesStoreEvent {
    let store: GesInternalStore
    let key: GesHandle
    let kind: GesStoreEventKind
}
