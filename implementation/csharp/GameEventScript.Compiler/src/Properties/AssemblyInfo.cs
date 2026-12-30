// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("GameEventScript.Compiler.Tests")]

// The CLI names the messages of its own `run` host.
[assembly: InternalsVisibleTo("GameEventScript.Tool")]

// Internal measurement harness needs separate AST and bytecode compilation scopes.
[assembly: InternalsVisibleTo("GameEventScript.ConformanceAdapter")]
