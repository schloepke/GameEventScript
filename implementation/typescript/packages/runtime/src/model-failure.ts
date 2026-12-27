// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The failure of a generated model's field whose type names details, `:Failure(#blocked) with :Obstacle`
 * (specs/Schemas.md#failures). A failure without details is its tag alone.
 */
export interface GesModelFailure<Tag, Details> {
    /** The reason why the field has no value. */
    readonly tag: Tag;
    /** What the failure says about its reason. */
    readonly details?: Details | undefined;
}
