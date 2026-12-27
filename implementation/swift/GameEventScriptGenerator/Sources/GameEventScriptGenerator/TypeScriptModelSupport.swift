// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The helper class of TypeScript models: the GES value conversions and comparisons that every model of a file shares, in the
// rules of the C# and Swift models. Reads throw GesWireError with the value path's code at the path they are given. A Box, a
// Disc and a Poly have no GES value in the TypeScript client; they convert as the Record snapshots that value JSON writes of
// them, `:Box(lower, upper, center, size)`, `:Disc(center, radius)` and `:Poly(points)`.
enum GesTypeScriptModelSupport {
    static func write(_ code: inout GesSchemaPlanner.Code, _ messages: Bool, _ geometry: Bool, _ handles: Bool, _ handleMaps: Bool, _ flags: Bool, _ spatial: Bool, _ failures: Bool) {
        // Only a plain nothing is an absent value where a value may be a failure.
        var text = head
        if failures {
            text = GesComputedEmitter.replace(text, "!value.isNothing ||", "!__GesModels.absent(value) ||")
            text = GesComputedEmitter.replace(text, "(value.isNothing ?", "(__GesModels.absent(value) ?")
        }
        if geometry || spatial { text += "\n" + self.geometry }
        if handles { text += "\n" + self.handles }
        if handleMaps { text += "\n" + self.handleMaps }
        if flags { text += "\n" + self.flags }
        if spatial { text += "\n" + self.spatial }
        if failures { text += "\n" + self.failures }
        if messages { text += "\n" + self.messages }
        text += "}"
        for line in text.split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
    }

    private static let head = #"""
        /** @internal The GES value conversions of the models of this file. */
        export class __GesModels {
            /** The path of a field below a path. */
            static path(path: string, field: string): string {
                return path === "" ? field : path + "." + field;
            }

            /** A value that does not convert: nothing where a value is required, or a value of another type. */
            static failure(value: GesValue, path: string): GesWireError {
                return new GesWireError(value.isNothing ? GesWireError.nothingValue : GesWireError.typeMismatch, path);
            }

            static fail(value: GesValue, path: string): never {
                throw __GesModels.failure(value, path);
            }

            /** The result of a read, or undefined where it fails with a GesWireError. */
            static attempt<T>(read: () => T): T | undefined {
                try {
                    return read();
                } catch (error) {
                    if (error instanceof GesWireError) return undefined;
                    throw error;
                }
            }

            /** Whether a computation succeeds. */
            static fits(compute: () => unknown): boolean {
                try {
                    compute();
                    return true;
                } catch {
                    return false;
                }
            }

            /** The fields of a Record of the schema, or of a Map whose keys are all fields of it. */
            static fields(value: GesValue, name: string, names: readonly string[], path: string): GesValueMap {
                const fields = value.asMap;
                if (fields !== undefined) {
                    const type = value.customTypeName;
                    if (type !== undefined ? type === name : __GesModels.known(fields, names)) return fields;
                }
                throw __GesModels.failure(value, path);
            }

            static known(fields: GesValueMap, names: readonly string[]): boolean {
                for (let index = 0; index < fields.length; index++) if (!names.includes(fields.key(index))) return false;
                return true;
            }

            static required(fields: GesValueMap, name: string, path: string): GesValue {
                const value = fields.get(name);
                if (value === undefined) throw new GesWireError(GesWireError.missingField, __GesModels.path(path, name));
                return value;
            }

            /** A Record without its absent optional fields, as the host keeps a state. */
            static record(name: string, keys: readonly string[], values: readonly GesValue[], absentable: readonly number[]): GesValue {
                const entries: [string, GesValue][] = [];
                values.forEach((value, index) => {
                    if (!value.isNothing || !absentable.includes(index)) entries.push([keys[index]!, value]);
                });
                return GesValue.record(name, entries);
            }

            /** A Record of the values by name. */
            static recordOf(name: string, keys: readonly string[], values: readonly GesValue[]): GesValue {
                return GesValue.record(
                    name,
                    keys.map((key, index): [string, GesValue] => [key, values[index]!]),
                );
            }

            /** The taken fields of a projection's source along their paths; a path through an absent Record gives nothing. */
            static select(source: GesValue, name: string, names: readonly string[], paths: readonly (readonly string[])[]): GesValue {
                return GesValue.record(
                    name,
                    names.map((field, index): [string, GesValue] => {
                        let current = source;
                        for (const segment of paths[index]!) current = current.asMap?.get(segment) ?? GesValue.nothing;
                        return [field, current];
                    }),
                );
            }

            static present<T>(value: T | undefined, encode: (value: T) => GesValue): GesValue {
                return value === undefined ? GesValue.nothing : encode(value);
            }

            static sameOptional<T>(left: T | undefined, right: T | undefined, equal: (left: T, right: T) => boolean): boolean {
                return left === undefined || right === undefined ? left === right : equal(left, right);
            }

            static sameList<T>(left: readonly T[], right: readonly T[], equal: (left: T, right: T) => boolean): boolean {
                if (left === right) return true;
                if (left.length !== right.length) return false;
                for (let index = 0; index < left.length; index++) if (!equal(left[index]!, right[index]!)) return false;
                return true;
            }

            /** An integer of a `number` field; a value that is no integer stays a binary64, which reading rejects. */
            static integerValue(value: number, unit: GesQuantityUnit): GesValue {
                return Number.isSafeInteger(value) ? GesValue.integer(BigInt(value), unit) : GesValue.float(value, unit);
            }

            static tagValue(name: string): GesValue {
                try {
                    return GesValue.tag(name);
                } catch {
                    return GesValue.nothing;
                }
            }

            static diceValue(rolls: readonly number[]): GesValue {
                return rolls.every((roll) => Number.isInteger(roll) && roll > 0 && roll <= 2147483647) ? GesValue.dice(rolls) : GesValue.nothing;
            }

            static mapValue(map: GesValueMap): GesValue {
                const keys: GesValue[] = [];
                const values: GesValue[] = [];
                for (let index = 0; index < map.length; index++) {
                    const handle = map.handleKey(index);
                    keys.push(handle === undefined ? GesValue.text(map.key(index)) : GesValue.handle(handle));
                    values.push(map.value(index));
                }
                return GesValue.mapOfKeys(keys, values);
            }

            static pointValue(point: GesPoint, unit: GesQuantityUnit): GesValue {
                return GesValue.point(point.x, point.y, point.z, unit);
            }

            static vectorValue(vector: GesVector, unit: GesQuantityUnit): GesValue {
                return GesValue.vector(vector.x, vector.y, vector.z, unit);
            }

            static readBoolean(value: GesValue, path: string): boolean {
                if (value.valueKind !== GesBytecodeTypeKind.boolean) throw __GesModels.failure(value, path);
                return value.asBoolean;
            }

            static readPercentage(value: GesValue, path: string): number {
                if (value.valueKind !== GesBytecodeTypeKind.percentage) throw __GesModels.failure(value, path);
                return value.floatValue!;
            }

            static readNumber(value: GesValue, path: string, unit: GesQuantityUnit): number {
                const number = __GesModels.number(value, unit);
                if (number === undefined) throw __GesModels.failure(value, path);
                return number;
            }

            /** A Number of the unit as a binary64, where it holds the value exactly. */
            static number(value: GesValue, unit: GesQuantityUnit): number | undefined {
                if (value.unit !== unit) return undefined;
                const integer = value.integerValue;
                if (integer !== undefined) {
                    const number = Number(integer);
                    return BigInt(number) === integer ? number : undefined;
                }
                return value.valueKind === GesBytecodeTypeKind.float ? value.floatValue : undefined;
            }

            /** An integer of a `number` field; one beyond ±(2^53 − 1) lies outside the field's declared range. */
            static readInteger(value: GesValue, path: string, unit: GesQuantityUnit): number {
                const integer = __GesModels.whole(value, unit);
                if (integer === undefined) throw __GesModels.failure(value, path);
                if (integer < -9007199254740991n || integer > 9007199254740991n) throw new GesWireError(GesWireError.outOfRange, path);
                return Number(integer);
            }

            static readBigInteger(value: GesValue, path: string, unit: GesQuantityUnit): bigint {
                const integer = __GesModels.whole(value, unit);
                if (integer === undefined) throw __GesModels.failure(value, path);
                return integer;
            }

            /** The Int64 of an integer Number of the unit, or of a binary64 that holds one exactly. */
            static whole(value: GesValue, unit: GesQuantityUnit): bigint | undefined {
                if (value.unit !== unit) return undefined;
                const integer = value.integerValue;
                if (integer !== undefined) return integer;
                if (value.valueKind !== GesBytecodeTypeKind.float) return undefined;
                const number = value.floatValue!;
                return Number.isInteger(number) && number >= -9223372036854775808 && number < 9223372036854775808 ? BigInt(number) : undefined;
            }

            static readText(value: GesValue, path: string): string {
                if (value.valueKind !== GesBytecodeTypeKind.text) throw __GesModels.failure(value, path);
                return value.textValue!;
            }

            /** A Tag's name, or a Text's. */
            static readTag(value: GesValue, path: string): string {
                const name = value.textValue;
                if (name === undefined) throw __GesModels.failure(value, path);
                return name;
            }

            /** A Tag or Text that names a member of a closed tag set. */
            static readClosedTag<T extends string>(value: GesValue, path: string, tags: Readonly<Record<string, T>>): T {
                const name = value.textValue;
                if (name === undefined || !Object.hasOwn(tags, name)) throw __GesModels.failure(value, path);
                return tags[name]!;
            }

            static readBytes(value: GesValue, path: string): Uint8Array {
                const bytes = value.bytesValue;
                if (bytes === undefined) throw __GesModels.failure(value, path);
                return bytes;
            }

            static readDice(value: GesValue, path: string): number[] {
                const rolls = value.diceRolls;
                if (rolls === undefined) throw __GesModels.failure(value, path);
                return [...rolls];
            }

            static readList<T>(value: GesValue, path: string, element: (value: GesValue, path: string) => T): T[] {
                const items = value.listValue;
                if (items === undefined) throw __GesModels.failure(value, path);
                const item = path + "[]";
                return items.map((entry) => element(entry, item));
            }

            static readValues(value: GesValue, path: string): GesValue[] {
                const items = value.listValue;
                if (items === undefined) throw __GesModels.failure(value, path);
                return [...items];
            }

            static readMap(value: GesValue, path: string): GesValueMap {
                if (value.valueKind !== GesBytecodeTypeKind.map) throw __GesModels.failure(value, path);
                return value.asMap!;
            }

            static readType(value: GesValue, path: string): GesTypeReference {
                const reference = value.typeReference;
                if (reference === undefined) throw __GesModels.failure(value, path);
                return reference;
            }

            static readHandler(value: GesValue, path: string): GesMessageSignature {
                const signature = value.signatureValue;
                if (signature === undefined) throw __GesModels.failure(value, path);
                return signature;
            }

            static readHandlerSet(value: GesValue, path: string): GesHandlerSet {
                const set = value.handlerSetValue;
                if (set === undefined) throw __GesModels.failure(value, path);
                return set;
            }

            static readNothing(value: GesValue, path: string): undefined {
                if (!value.isNothing) throw __GesModels.failure(value, path);
                return undefined;
            }

            static readPoint(value: GesValue, path: string, unit: GesQuantityUnit): GesPoint {
                if (value.valueKind !== GesBytecodeTypeKind.point || value.unit !== unit) throw __GesModels.failure(value, path);
                return new GesPoint(value.x, value.y, value.z);
            }

            static readVector(value: GesValue, path: string, unit: GesQuantityUnit): GesVector {
                if (value.valueKind !== GesBytecodeTypeKind.vector || value.unit !== unit) throw __GesModels.failure(value, path);
                return new GesVector(value.x, value.y, value.z);
            }

        """#

    private static let geometry = #"""
            static boxValue(box: GesBox, unit: GesQuantityUnit): GesValue {
                const { min, max } = box;
                return GesValue.record("Box", [
                    ["lower", GesValue.point(min.x, min.y, min.z, unit)],
                    ["upper", GesValue.point(max.x, max.y, max.z, unit)],
                    ["center", GesValue.point((min.x + max.x) * 0.5, (min.y + max.y) * 0.5, (min.z + max.z) * 0.5, unit)],
                    ["size", GesValue.vector(max.x - min.x, max.y - min.y, max.z - min.z, unit)],
                ]);
            }

            static discValue(disc: GesDisc, unit: GesQuantityUnit): GesValue {
                const { center } = disc;
                return GesValue.record("Disc", [
                    ["center", GesValue.point(center.x, center.y, center.z, unit)],
                    ["radius", GesValue.float(disc.radius, unit)],
                ]);
            }

            static polyValue(poly: GesPoly, unit: GesQuantityUnit): GesValue {
                return GesValue.record("Poly", [["points", GesValue.list(poly.points.map((point) => GesValue.point(point.x, point.y, point.z, unit)))]]);
            }

            static readBox(value: GesValue, path: string, unit: GesQuantityUnit): GesBox {
                if (value.customTypeName === "Box") {
                    const lower = __GesModels.attempt(() => __GesModels.readPoint(value.get("lower"), path, unit));
                    const upper = __GesModels.attempt(() => __GesModels.readPoint(value.get("upper"), path, unit));
                    if (lower !== undefined && upper !== undefined) return new GesBox(lower, upper);
                }
                throw __GesModels.failure(value, path);
            }

            static readDisc(value: GesValue, path: string, unit: GesQuantityUnit): GesDisc {
                if (value.customTypeName === "Disc") {
                    const center = __GesModels.attempt(() => __GesModels.readPoint(value.get("center"), path, unit));
                    const radius = __GesModels.number(value.get("radius"), unit);
                    if (center !== undefined && radius !== undefined) return new GesDisc(center, radius);
                }
                throw __GesModels.failure(value, path);
            }

            static readPoly(value: GesValue, path: string, unit: GesQuantityUnit): GesPoly {
                const points = value.customTypeName === "Poly" ? __GesModels.attempt(() => __GesModels.readList(value.get("points"), path, (point) => __GesModels.readPoint(point, path, unit))) : undefined;
                if (points === undefined) throw __GesModels.failure(value, path);
                return new GesPoly(points);
            }

        """#

    private static let handles = #"""
            /** A handle of the type that `matching` reads, with a version where `versioned` requires one. */
            static readHandle<T>(value: GesValue, path: string, matching: (handle: GesHandle) => T | undefined, versioned: boolean): T {
                const handle = value.handleValue;
                const result = handle === undefined ? undefined : matching(handle);
                if (result === undefined || (versioned && !handle!.hasVersion)) throw __GesModels.failure(value, path);
                return result;
            }

        """#

    private static let handleMaps = #"""
            static handleMapValue<K, V>(entries: readonly (readonly [K, V])[], key: (key: K) => GesValue, value: (value: V) => GesValue): GesValue {
                return GesValue.mapOfKeys(
                    entries.map(([entryKey]) => key(entryKey)),
                    entries.map(([, entryValue]) => value(entryValue)),
                );
            }

            /** The entries of a Map whose keys are all handles. */
            static readHandleMap<K, V>(value: GesValue, path: string, key: (value: GesValue, path: string) => K, element: (value: GesValue, path: string) => V): [K, V][] {
                if (value.valueKind !== GesBytecodeTypeKind.map) throw __GesModels.failure(value, path);
                const map = value.asMap!;
                const entries: [K, V][] = [];
                for (let index = 0; index < map.length; index++) {
                    const handle = map.handleKey(index);
                    if (handle === undefined) throw __GesModels.failure(value, path);
                    entries.push([key(GesValue.handle(handle), path), element(map.value(index), path)]);
                }
                return entries;
            }

            /** Whether two handle Maps hold equal values under equal handles, in any order. */
            static sameEntries<K extends { equals(other: K): boolean }, V>(left: readonly (readonly [K, V])[], right: readonly (readonly [K, V])[], equal: (left: V, right: V) => boolean): boolean {
                if (left.length !== right.length) return false;
                return left.every(([key, value]) => right.some(([other, held]) => key.equals(other) && equal(value, held)));
            }

        """#

    private static let flags = #"""
            /** A Map of the set flags to true, in declared order. */
            static flagsValue<T extends string>(set: ReadonlySet<T>, names: Readonly<Record<string, T>>): GesValue {
                const entries: [string, GesValue][] = [];
                for (const name of Object.keys(names)) if (set.has(names[name]!)) entries.push([name, GesValue.boolean(true)]);
                return GesValue.map(entries);
            }

            /** The flags of a Map from flag names to Booleans, those set to true. */
            static readFlags<T extends string>(value: GesValue, path: string, names: Readonly<Record<string, T>>): Set<T> {
                if (value.valueKind !== GesBytecodeTypeKind.map) throw __GesModels.failure(value, path);
                const fields = value.asMap!;
                const set = new Set<T>();
                for (let index = 0; index < fields.length; index++) {
                    const key = fields.key(index);
                    const entry = fields.value(index);
                    if (!Object.hasOwn(names, key) || entry.valueKind !== GesBytecodeTypeKind.boolean) throw __GesModels.failure(value, path);
                    if (entry.asBoolean) set.add(names[key]!);
                }
                return set;
            }

            static sameSet<T>(left: ReadonlySet<T>, right: ReadonlySet<T>): boolean {
                if (left.size !== right.size) return false;
                for (const item of left) if (!right.has(item)) return false;
                return true;
            }

        """#

    private static let spatial = #"""
            /** The GES value of a spatial computed field, nothing where it is absent. */
            static spatialValue(value: GesVector | GesPoint | GesBox | GesDisc | GesPoly | undefined, unit: GesQuantityUnit): GesValue {
                if (value === undefined) return GesValue.nothing;
                if (value instanceof GesVector) return __GesModels.vectorValue(value, unit);
                if (value instanceof GesPoint) return __GesModels.pointValue(value, unit);
                if (value instanceof GesBox) return __GesModels.boxValue(value, unit);
                if (value instanceof GesDisc) return __GesModels.discValue(value, unit);
                return __GesModels.polyValue(value, unit);
            }

        """#

    private static let failures = #"""
            /** Whether a value is absent: a plain nothing, since a failure says why there is none. */
            static absent(value: GesValue): boolean {
                return value.isNothing && !value.isFailure;
            }

            static failureValue(tag: string, details = GesValue.nothing): GesValue {
                return __GesModels.tagValue(tag).isNothing ? GesValue.nothing : GesValue.failure(tag, details);
            }

            static readFailure<T>(value: GesValue, path: string, tag: (value: GesValue, path: string) => T): T {
                if (value.failureTag === undefined || !value.failureDetails.isNothing) throw __GesModels.failure(value, path);
                return tag(GesValue.tag(value.failureTag), path);
            }

            static readReason<T, D>(
                value: GesValue,
                path: string,
                tag: (value: GesValue, path: string) => T,
                details: (value: GesValue, path: string) => D | undefined,
            ): GesModelFailure<T, D> {
                if (value.failureTag === undefined) throw __GesModels.failure(value, path);
                return { tag: tag(GesValue.tag(value.failureTag), path), details: details(value.failureDetails, path) };
            }

        """#

    private static let messages = #"""
            /** A GES message of generated values, whose names, labels and tags are valid by construction. */
            static message(name: string, labels: readonly string[], values: readonly GesValue[], tags: readonly string[]): GameEventScriptMessage {
                return new GameEventScriptMessage(
                    name,
                    values.map((value, index) => new GesMessageArgument(labels[index]!, value)),
                    tags,
                );
            }

            /** The value of the argument at an index with its declared label; only the arguments before `count` take part. */
            static argument(message: GameEventScriptMessage, index: number, count: number, label: string, path: string): GesValue {
                if (index >= count) throw new GesWireError(GesWireError.missingField, path);
                if (message.arguments.nameAt(index) !== label) throw new GesWireError(GesWireError.typeMismatch, path);
                return message.arguments.valueAt(index);
            }

            static checkTags(message: GameEventScriptMessage, tags: readonly string[], path: string): void {
                for (const tag of message.tags) if (!tags.includes(tag)) throw new GesWireError(GesWireError.unknownTag, path);
            }

            /** The message a set's envelope carries as its last argument `message`, and the count of the parameters before it. */
            static envelope(message: GameEventScriptMessage, path: string): [GameEventScriptMessage, number] {
                if (message.tags.length > 0) throw new GesWireError(GesWireError.unknownTag, path);
                const items = message.arguments;
                const last = items.count - 1;
                if (last < 0 || items.nameAt(last) !== "message") {
                    for (let index = 0; index < items.count; index++) {
                        if (items.nameAt(index) === "message") throw new GesWireError(GesWireError.typeMismatch, __GesModels.path(path, "message"));
                    }
                    throw new GesWireError(GesWireError.missingField, __GesModels.path(path, "message"));
                }
                const carried = items.valueAt(last).messageValue;
                if (carried === undefined) throw new GesWireError(GesWireError.typeMismatch, __GesModels.path(path, "message"));
                return [carried, last];
            }

        """#
}
