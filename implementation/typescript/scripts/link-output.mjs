// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Prepares the compiled output below artifacts/typescript for Node.js: marks it as ES modules and resolves the package
// names `@gameeventscript/runtime` and `@gameeventscript/network`, each with its further entry points (`/encode`, `/handle-id`, `/lease`),
// which the network package and generated code import, to the compiled entry points through re-exporting shims, so every
// importer shares one module instance.
import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const output = join(dirname(fileURLToPath(import.meta.url)), "../../../artifacts/typescript");
mkdirSync(output, { recursive: true });
writeFileSync(join(output, "package.json"), '{"type":"module"}\n');
for (const [name, ...further] of [["runtime", "encode", "handle-id"], ["network", "lease"]]) {
    const directory = join(output, "node_modules/@gameeventscript", name);
    mkdirSync(directory, { recursive: true });
    const exports = { ".": "./index.js" };
    for (const entry of further) exports["./" + entry] = `./${entry}.js`;
    writeFileSync(join(directory, "package.json"), JSON.stringify({ name: `@gameeventscript/${name}`, private: true, type: "module", exports }) + "\n");
    writeFileSync(join(directory, "index.js"), `export * from "../../../packages/${name}/src/index.js";\n`);
    for (const entry of further) writeFileSync(join(directory, entry + ".js"), `export * from "../../../packages/${name}/src/${entry}.js";\n`);
}
