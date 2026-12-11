// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The GameEventScript client runtime: immutable values, messages, signatures, handles and type references, and the
 * message/value JSON V1 codec, for browsers and Node.js without dependencies.
 * @packageDocumentation
 */

export { GesApiError, GesError, GesMessageError, GesMessageFormatError, type GesMessageErrorReason } from "./errors.js";
export { GesHandle } from "./handle.js";
export { GesBytecodeTypeKind } from "./kinds.js";
export { GesValueMap } from "./map.js";
export { GameEventScriptMessage, GesHandlerSet, GesMessageArgument, GesMessageArguments, GesMessageSignature } from "./message.js";
export { GesQuantityUnit } from "./quantity-units.generated.js";
export { GesFloatRange, GesIntegerRange, GesSeries, type GesSeriesKind } from "./ranges.js";
export { GesTypeReference, type GesTypeReferenceKind } from "./type-reference.js";
export { GesQuantityUnits } from "./units.js";
export { GesValue } from "./value.js";
