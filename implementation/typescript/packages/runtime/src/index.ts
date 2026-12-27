// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The GameEventScript client runtime: immutable values, messages, signatures, handles and type references, the
 * date and time values, the message/value JSON V1 codec, the schema wire primitives and deltas of types bound from a generation layout, and a
 * monotonic clock, for browsers and Node.js without dependencies.
 * @packageDocumentation
 */

export { GesBitReader, GesBitWriter } from "./bits.js";
export type { GesChangeBase } from "./change-base.js";
export { GesSystemClock, GesVirtualClock, type GesClock } from "./clock.js";
export { GesApiError, GesError, GesMessageError, GesMessageFormatError, GesWireError, type GesApiErrorReason, type GesMessageErrorReason } from "./errors.js";
export { GesBox, GesDisc, GesPoint, GesPoly, GesVector } from "./geometry.js";
export { GesHandle } from "./handle.js";
export { GesBytecodeTypeKind } from "./kinds.js";
export { GesValueMap } from "./map.js";
export type { GesModelFailure } from "./model-failure.js";
export { GameEventScriptMessage, GesHandlerSet, GesMessageArgument, GesMessageArguments, GesMessageSignature } from "./message.js";
export { GesQuantityUnit } from "./quantity-units.generated.js";
export { GesFloatRange, GesIntegerRange, GesSeries, type GesSeriesKind } from "./ranges.js";
export { GesTypeReference, type GesTypeReferenceKind } from "./type-reference.js";
export { GesSchemaDelta, type GesSchemaDeltaDecoded } from "./schema-delta.js";
export {
    GesBoundSchema,
    GesSchemaLayout,
    type GesLayoutHandleKey,
    type GesLayoutHandleType,
    type GesLayoutNetwork,
    type GesLayoutOwner,
    type GesLayoutRoute,
    type GesLayoutStore,
    type GesLayoutSubscription,
    type GesSchemaKind,
} from "./schema-layout.js";
export { GesSchemaValues } from "./schema-values.js";
export { GesQuantityUnits } from "./units.js";
export { GesValueJson, type GesJsonNode } from "./json.js";
export { GesDate, GesDateTime, GesDuration, GesInstant, GesTime, GesYearMonth, GesYearWeek } from "./temporal.js";
export { GesValue } from "./value.js";
export { GesWireRules } from "./wire-rules.js";
