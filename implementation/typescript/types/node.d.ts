// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The few Node.js APIs that the tests and the Conformance adapter use, declared here so that the workspace needs no
// dev dependency beyond TypeScript and esbuild. The runtime package itself never includes this file: it stays free of
// Node and DOM types.

declare module "node:test" {
    /** Registers a test; a thrown error or rejected promise fails it. */
    export default function test(name: string, body: () => void | Promise<void>): void;
}

declare module "node:assert/strict" {
    interface Assert {
        /** Fails unless the value is truthy. */
        (value: unknown, message?: string): void;
        /** Fails unless the values are identical by `Object.is`. */
        equal(actual: unknown, expected: unknown, message?: string): void;
        /** Fails when the values are identical by `Object.is`. */
        notEqual(actual: unknown, expected: unknown, message?: string): void;
        /** Fails unless the values are structurally equal. */
        deepEqual(actual: unknown, expected: unknown, message?: string): void;
        /** Fails unless the function throws an error that satisfies the predicate. */
        throws(body: () => unknown, check?: ((error: unknown) => boolean) | object, message?: string): void;
        /** Fails unless the value is truthy. */
        ok(value: unknown, message?: string): void;
    }

    const assert: Assert;
    export default assert;
}

declare module "node:fs" {
    /** Reads a file or file descriptor completely. */
    export function readFileSync(path: string | number, encoding: "utf8"): string;
    /** Writes text to a file or file descriptor. */
    export function writeFileSync(path: string | number, data: string): void;
}

declare module "node:process" {
    const process: {
        /** Command-line arguments; the first two are the executable and the script. */
        readonly argv: readonly string[];
        /** The exit code used when the process ends normally. */
        exitCode: number | undefined;
    };
    export default process;
}
