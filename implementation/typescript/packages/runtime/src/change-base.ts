// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The base of a change operation (specs/HostRuntime.md#change-bases), the value its writer read before the change: the
 * entry was absent, up to 8 bytes of the value's canonical encoding, or the FNV-1a 64 hash of a longer encoding.
 * `GesChangeBase.of` in the entry point `@gameeventscript/runtime/encode` computes it from a state.
 */
export type GesChangeBase = { readonly kind: "absent" } | { readonly kind: "bytes"; readonly bytes: Uint8Array } | { readonly kind: "hash"; readonly hash: bigint };
