// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Syntax;

// What a validation read, source by source in the order of the sources, also beside errors. Only a validator that an editor asks keeps it
// (`KeepAnalysis`), so that a host holds no tree.
internal sealed record GesScriptAnalysis(GesSyntaxTree[] Trees, GesParsedScript[] Modules, GesExchangeNotes[] Notes, GesImportResolver Imports);
