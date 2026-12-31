// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Runtime clients use these types through this module. They belong to Syntax, which reports the first diagnostics and owns the lexical
// tables and the declarations of schemas.
@_exported import enum GameEventScriptSyntax.GesConflictPolicy
@_exported import struct GameEventScriptSyntax.GesDiagnostic
@_exported import enum GameEventScriptSyntax.GesDiagnosticCodes
@_exported import enum GameEventScriptSyntax.GesDiagnosticPhase
@_exported import enum GameEventScriptSyntax.GesDiagnosticSeverity
@_exported import enum GameEventScriptSyntax.GesDiagnosticSymbolKind
@_exported import enum GameEventScriptSyntax.GesHandleVersionKind
@_exported import enum GameEventScriptSyntax.GesQuantityUnit
@_exported import enum GameEventScriptSyntax.GesRemovePolicy
@_exported import enum GameEventScriptSyntax.GesSchemaAnchorKind
@_exported import enum GameEventScriptSyntax.GesSchemaBlockPart
@_exported import enum GameEventScriptSyntax.GesSchemaTypeBound
@_exported import enum GameEventScriptSyntax.GesSchemaTypeKind
@_exported import struct GameEventScriptSyntax.GesSourceLocation
