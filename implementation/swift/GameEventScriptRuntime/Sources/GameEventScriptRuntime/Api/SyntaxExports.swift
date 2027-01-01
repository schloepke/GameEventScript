// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Runtime clients use these types through this module. They belong to Syntax, which reports the first diagnostics and owns the lexical
// tables and the declarations of schemas.
@_exported import enum GameEventScriptSyntax.GesApiError
@_exported import class GameEventScriptSyntax.GesBoundNetwork
@_exported import class GameEventScriptSyntax.GesBoundSchema
@_exported import enum GameEventScriptSyntax.GesConflictPolicy
@_exported import struct GameEventScriptSyntax.GesDiagnostic
@_exported import enum GameEventScriptSyntax.GesDiagnosticCodes
@_exported import enum GameEventScriptSyntax.GesDiagnosticPhase
@_exported import enum GameEventScriptSyntax.GesDiagnosticSeverity
@_exported import enum GameEventScriptSyntax.GesDiagnosticSymbolKind
@_exported import class GameEventScriptSyntax.GesExtensionDeclaration
@_exported import struct GameEventScriptSyntax.GesExtensionReference
@_exported import class GameEventScriptSyntax.GesExternalConstructorDeclaration
@_exported import class GameEventScriptSyntax.GesExternalDeclaration
@_exported import struct GameEventScriptSyntax.GesExternalTypeConstructorReference
@_exported import struct GameEventScriptSyntax.GesHandleKey
@_exported import class GameEventScriptSyntax.GesHandleType
@_exported import enum GameEventScriptSyntax.GesHandleVersionKind
@_exported import class GameEventScriptSyntax.GesImportSet
@_exported import enum GameEventScriptSyntax.GesMessageError
@_exported import class GameEventScriptSyntax.GesNetwork
@_exported import enum GameEventScriptSyntax.GesNetworkClass
@_exported import class GameEventScriptSyntax.GesNetworkOwner
@_exported import class GameEventScriptSyntax.GesNetworkRoute
@_exported import enum GameEventScriptSyntax.GesNetworkSide
@_exported import class GameEventScriptSyntax.GesNetworkStore
@_exported import class GameEventScriptSyntax.GesNetworkSubscription
@_exported import enum GameEventScriptSyntax.GesNetworkVerb
@_exported import enum GameEventScriptSyntax.GesQuantityUnit
@_exported import enum GameEventScriptSyntax.GesRemovePolicy
@_exported import class GameEventScriptSyntax.GesSchema
@_exported import enum GameEventScriptSyntax.GesSchemaAnchorKind
@_exported import struct GameEventScriptSyntax.GesSchemaAxisInfo
@_exported import enum GameEventScriptSyntax.GesSchemaBlockPart
@_exported import struct GameEventScriptSyntax.GesSchemaBound
@_exported import struct GameEventScriptSyntax.GesSchemaComputedFieldInfo
@_exported import struct GameEventScriptSyntax.GesSchemaConstantInfo
@_exported import struct GameEventScriptSyntax.GesSchemaDefaultEntryInfo
@_exported import struct GameEventScriptSyntax.GesSchemaDefaultInfo
@_exported import enum GameEventScriptSyntax.GesSchemaDefaultKind
@_exported import struct GameEventScriptSyntax.GesSchemaError
@_exported import struct GameEventScriptSyntax.GesSchemaField
@_exported import struct GameEventScriptSyntax.GesSchemaFieldInfo
@_exported import enum GameEventScriptSyntax.GesSchemaKind
@_exported import struct GameEventScriptSyntax.GesSchemaParameterInfo
@_exported import class GameEventScriptSyntax.GesSchemaParameters
@_exported import class GameEventScriptSyntax.GesSchemaSet
@_exported import struct GameEventScriptSyntax.GesSchemaSource
@_exported import struct GameEventScriptSyntax.GesSchemaTakeInfo
@_exported import struct GameEventScriptSyntax.GesSchemaType
@_exported import enum GameEventScriptSyntax.GesSchemaTypeBound
@_exported import enum GameEventScriptSyntax.GesSchemaTypeKind
@_exported import struct GameEventScriptSyntax.GesSourceLocation
