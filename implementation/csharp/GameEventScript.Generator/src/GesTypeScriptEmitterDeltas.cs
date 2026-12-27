// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Globalization;

namespace GameEventScript.Generator;

// Wire values, comparison, copying, quantization and deltas of generated TypeScript records, as GesSwiftEmitterDeltas.
// Comparison and deltas use wire values: indices and stored bits, never raw doubles. Locals carry the node of their value.
internal sealed partial class GesTypeScriptEmitter
{
    // The level argument that a recursive List's own helpers take.
    private static string Level(GesPlanValue value) => value.Depth > 0 ? ", level" : "";

    private static bool Scalar(GesPlanValue value) => value.Encoding.Kind is GesLayoutKind.Boolean or GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags
        || GesTemporalPlan.IsScalar(value);

    private static IEnumerable<GesPlanValue> Scalars(GesPlanValue value)
    {
        if (Scalar(value)) yield return value;
        foreach (var axis in value.Axes) yield return axis;
        foreach (var corner in value.Corners)
        {
            if (Scalar(corner)) yield return corner;
            foreach (var axis in corner.Axes) yield return axis;
        }

        foreach (var alternative in value.Alternatives)
            foreach (var nested in Scalars(alternative)) yield return nested;
        if (value.Item is null && value.Element is not null)
            foreach (var nested in Scalars(value.Element)) yield return nested;
    }

    private static string Target(string field) => "this." + Member(field);

    private static string Other(string owner, string field) => owner + "." + Member(field);

    private void Extras(GesSchemaPlanner.Code code, GesPlanType type, bool deltas)
    {
        foreach (var field in type.Fields)
            foreach (var value in Scalars(field.Value)) Helpers(code, value);

        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__same", $"other: {_owner}, paths: readonly string[], at: number{LevelParameter(type)}", ": boolean", inner =>
        {
            foreach (var field in type.Fields)
            {
                if (!field.Optional)
                {
                    Same(inner, field.Value, Target(field.Base), Other("other", field.Base), "this", "other");
                    continue;
                }

                var node = N(field.Value.Node);
                inner.Line($"const a{node} = {Target(field.Base)};");
                inner.Line($"const b{node} = {Other("other", field.Base)};");
                inner.Line($"if ((a{node} === undefined) !== (b{node} === undefined)) return false;");
                inner.Open($"if (a{node} !== undefined && b{node} !== undefined) {{");
                Same(inner, field.Value, "a" + node, "b" + node, "this", "other");
                inner.Close();
            }

            foreach (var (_, name, _) in type.Tags) inner.Line($"if (this.{Member(name)} !== other.{Member(name)}) return false;");
            inner.Line("return true;");
        });

        code.Blank();
        code.Line("/** Copies the values of another record into this one. */");
        Function(code, "copyFrom", $"other: {_owner}", ": void", inner =>
        {
            inner.Line("if (this === other) return;");
            foreach (var field in type.Fields) CopyField(inner, field, "other");
            foreach (var (_, name, _) in type.Tags) inner.Line($"this.{Member(name)} = other.{Member(name)};");
        });

        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__quantize", $"paths: readonly string[], at: number{LevelParameter(type)}", ": void", inner =>
        {
            foreach (var field in type.Fields)
            {
                if (!Quantized(field.Value)) continue;
                if (!field.Optional)
                {
                    Quantize(inner, field.Value, Target(field.Base));
                    continue;
                }

                var node = N(field.Value.Node);
                inner.Line($"let q{node} = {Target(field.Base)};");
                inner.Open($"if (q{node} !== undefined) {{");
                Quantize(inner, field.Value, "q" + node);
                inner.Line($"{Target(field.Base)} = q{node};");
                inner.Close();
            }
        });
        if (type.IsFailure) RecordDeltas(code, type);
        if (type.IsItem) return;

        code.Blank();
        code.Line("/**");
        code.Line($" * Returns whether another {Kind(type)} has the same wire values, so that it writes the same bytes.");
        code.Line(" * @throws {@link GesWireError} when a compared value has no wire value, such as a number outside its range.");
        code.Line(" */");
        code.Open($"wireEquals(other: {_owner}): boolean {{");
        code.Line($"return this.__same(other, {_owner}.__paths, 0);");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Replaces every quantized value by the value its index decodes to, which a receiver reads.");
        code.Line(" * @throws {@link GesWireError} when a quantized value lies outside its range.");
        code.Line(" */");
        code.Open("quantize(): void {");
        code.Line($"this.__quantize({_owner}.__paths, 0);");
        code.Close();
        if (GesSchemaPlanner.TextKey(type)) TextKeyHelpers(code, type);
        else if (type.Fields.Count > 0 && type.Fields[0].Key) KeyOrder(code, type);
        if (!deltas) return;
        foreach (var field in type.Fields) SameHelper(code, field.Value);
        foreach (var field in type.Fields) KeyedHelpers(code, field.Value);
        if (type.Layout.PackedWidth > 0) PackedDeltas(code);
        else Deltas(code, type);
    }

    // The wire value of a scalar, its read with the checks of its encoding, and its value from a wire value.
    private void Helpers(GesSchemaPlanner.Code code, GesPlanValue value)
    {
        var node = N(value.Node);
        var type = TypeName(value);
        // A date and time value's wire value is that of its count, an integer with a range.
        var temporal = GesTemporalPlan.IsScalar(value);
        var count = temporal ? GesTemporalPlan.Count(value) : value;
        var wire = value.Encoding.Kind == GesLayoutKind.Boolean ? "number" : WireIsBig(count) ? "bigint" : "number";
        code.Blank();
        code.Line("/** @internal */");
        Function(code, $"static __wire{node}", $"value: {type}, paths: readonly string[], at: number", $": {wire}", inner =>
        {
            if (value.Encoding.Kind == GesLayoutKind.Boolean) inner.Line("return value ? 1 : 0;");
            else inner.Line($"return {WireExpression(inner, count, temporal ? "value." + GesTemporalPlan.CountMember(value.Encoding.TemporalKind, true) : "value")};");
        });
        code.Blank();
        code.Line("/** @internal */");
        Function(code, $"static __read{node}", "reader: GesBitReader, paths: readonly string[], at: number", $": {wire}", inner =>
        {
            if (value.Encoding.Kind == GesLayoutKind.Boolean) inner.Line($"return reader.read(1, {Path(value)});");
            else inner.Line($"return {ReadWire(inner, count)};");
        });
        code.Blank();
        code.Line("/** @internal */");
        code.Line(value.Encoding.Kind == GesLayoutKind.Boolean
            ? $"static __value{node}(wire: number): boolean {{ return wire !== 0; }}"
            : temporal
                ? $"static __value{node}(wire: {wire}): {type} {{ return {GesTemporalPlan.TypeScriptValue(value.Encoding.TemporalKind, ValueExpression(count, "wire"))}; }}"
                : $"static __value{node}(wire: {wire}): {type} {{ return {ValueExpression(value, "wire")}; }}");
    }

    // The members of a handle's wire parts in node order: the id of a type with a part is its root's.
    private List<(GesPlanValue Part, string A, string B)> HandleMembers(GesPlanValue value, string a, string b)
    {
        var (id, version, part) = HandleParts(value);
        var members = new List<(GesPlanValue, string, string)> { (id, a + GesCSharpEmitter.IdMember(value, true), b + GesCSharpEmitter.IdMember(value, true)) };
        if (version is not null) members.Add((version, $"{a}.version", $"{b}.version"));
        if (part is not null) members.Add((part, $"{a}.part", $"{b}.part"));
        return members;
    }

    // Whether two parts of handles differ: a Text by its UTF-8 bytes, a hash by its bytes, an integer by its value.
    private static string Differs(GesPlanValue part, string a, string b)
    {
        if (part.Encoding.Kind == GesLayoutKind.Text) return $"!GesWireRules.sameText({a}, {b})";
        if (part.Encoding.Kind == GesLayoutKind.Bytes) return $"({a} === undefined || {b} === undefined ? {a} !== {b} : !GesWireRules.sameBytes({a}, {b}))";
        return $"{a} !== {b}";
    }

    // A handle changes as a group: one change bit per part, then each changed part whole.
    private void HandleDelta(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b, string set)
    {
        var node = N(value.Node);
        var members = HandleMembers(value, a, b);
        code.Open("{");
        code.Line($"const first{node} = writer.bitPosition;");
        code.Line($"writer.write(0, {N(members.Count)});");
        for (var index = 0; index < members.Count; index++)
        {
            var (part, first, second) = members[index];
            var partNode = N(part.Node);
            if (part.Base == "Version")
            {
                code.Line($"const version{partNode} = {first};");
                code.Line($"if (version{partNode} === undefined) {Throw("missingVersion", part)}");
                code.Open($"if ({Differs(part, "version" + partNode, second)}) {{");
                if (part.Encoding.Kind == GesLayoutKind.Bytes) code.Line($"writer.writeBytes(version{partNode});");
                else Write(code, part, "version" + partNode);
            }
            else
            {
                code.Open($"if ({Differs(part, first, second)}) {{");
                WriteHandleKey(code, part, first);
            }

            code.Line($"writer.setBit(first{node} + {N(index)});");
            code.Line($"{set} = true;");
            code.Close();
        }

        code.Line($"if (!{set}) writer.rewind(first{node});");
        code.Close();
    }

    // Reads the changed parts of a handle, each different from the baseline's, and builds it from them and the baseline's.
    private void ReadHandleDelta(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b)
    {
        var node = N(value.Node);
        var members = HandleMembers(value, a, b);
        code.Open("{");
        // The change bits precede the payloads.
        foreach (var member in members) code.Line($"const set{N(member.Part.Node)} = reader.read(1, {Path(value)}) === 1;");
        code.Line($"if ({string.Join(" && ", members.ConvertAll(member => "!set" + N(member.Part.Node)))}) {Throw("invalidDelta", value)}");
        foreach (var (part, _, second) in members)
        {
            var partNode = N(part.Node);
            var local = part.Base.ToLowerInvariant() + node;
            if (part.Base == "Version")
            {
                code.Line($"let {local} = {second};");
                code.Line($"if ({local} === undefined) {Throw("missingVersion", part)}");
            }
            else code.Line($"let {local} = {second};");
            code.Open($"if (set{partNode}) {{");
            if (part.Base == "Version" && part.Encoding.Kind == GesLayoutKind.Bytes)
            {
                code.Line($"const hash{partNode} = new Uint8Array({part.Encoding.MaxCount.ToString(CultureInfo.InvariantCulture)});");
                code.Line($"reader.readBytes(hash{partNode}, {Path(part)});");
                code.Line($"if (GesWireRules.sameBytes(hash{partNode}, {local})) {Throw("invalidDelta", part)}");
                code.Line($"{local} = hash{partNode};");
            }
            else if (part.Encoding.Kind == GesLayoutKind.Text)
            {
                code.Line($"const text{partNode} = GesWireRules.readText(reader, {N(part.Encoding.Width)}, {part.Encoding.MaxCount.ToString(CultureInfo.InvariantCulture)}, undefined, {Path(part)});");
                if (part.Base == "Id" && GesCSharpEmitter.HoldsIdValues(value)) code.Line($"if (!{GesCSharpEmitter.IdType(value)}.isIdText(text{partNode})) {Throw("invalidText", part)}");
                code.Line($"if (GesWireRules.sameText(text{partNode}, {local})) {Throw("invalidDelta", part)}");
                code.Line($"{local} = text{partNode};");
            }
            else
            {
                code.Line($"let read{partNode}: bigint;");
                Read(code, part, "read" + partNode);
                code.Line($"if (read{partNode} === {local}) {Throw("invalidDelta", part)}");
                code.Line($"{local} = read{partNode};");
            }

            code.Close();
        }

        code.Line($"{a} = {HandleConstruction(value, members.Exists(member => member.Part.Base == "Version"), node)};");
        code.Close();
    }

    // Returns false from the enclosing function when the wire values of a and b differ.
    private void Same(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b, string ownerA, string ownerB)
    {
        var node = N(value.Node);
        switch (value.Encoding.Kind)
        {
            case GesLayoutKind.Boolean:
                code.Line($"if ({a} !== {b}) return false;");
                break;
            case GesLayoutKind.Handle:
                foreach (var (part, first, second) in HandleMembers(value, a, b)) code.Line($"if ({Differs(part, first, second)}) return false;");
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags:
            case GesLayoutKind.Temporal when GesTemporalPlan.IsScalar(value):
                code.Line($"if ({_owner}.__wire{node}({a}, paths, at) !== {_owner}.__wire{node}({b}, paths, at)) return false;");
                break;
            case GesLayoutKind.Text:
                code.Line($"if (!GesWireRules.sameText({a}, {b})) return false;");
                break;
            case GesLayoutKind.Bytes:
                code.Line($"if (!GesWireRules.sameBytes({a}, {b})) return false;");
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                foreach (var axis in value.Axes) Same(code, axis, a + "." + Member(axis.Base), b + "." + Member(axis.Base), ownerA, ownerB);
                break;
            case GesLayoutKind.Box or GesLayoutKind.Disc or GesLayoutKind.Temporal:
                foreach (var corner in value.Corners) Same(code, corner, a + "." + Member(corner.Base), b + "." + Member(corner.Base), ownerA, ownerB);
                break;
            case GesLayoutKind.Schema:
                code.Line($"if (!{a}.__same({b}, paths, at + {N(value.Node + 1)}{NextLevel(value)})) return false;");
                break;
            case GesLayoutKind.List:
                if (value.Depth > 0) OpenLevels(code, value, $"{a}.length + {b}.length");
                code.Line($"if ({a}.length !== {b}.length) return false;");
                code.Open($"for (let index{node} = 0; index{node} < {a}.length; index{node}++) {{");
                var element = value.Element!;
                if (value.Item is not null) code.Line($"if (!{a}[index{node}]!.__same({b}[index{node}]!, paths, at + {N(element.Node)}{ItemLevel(element)})) return false;");
                else Same(code, element, $"{a}[index{node}]!", $"{b}[index{node}]!", ownerA, ownerB);
                code.Close();
                if (value.Depth > 0) code.Close();
                break;
            case GesLayoutKind.Union:
                code.Line($"if ({a} !== {b}) return false;");
                if (!value.Alternatives.Exists(alternative => alternative.Encoding.Kind != GesLayoutKind.Nothing)) break;
                code.Line($"switch ({a}) {{");
                foreach (var alternative in value.Alternatives)
                {
                    if (alternative.Encoding.Kind == GesLayoutKind.Nothing) continue;
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    Same(code, alternative, Other(ownerA, alternative.Base), Other(ownerB, alternative.Base), ownerA, ownerB);
                    code.Line("break;");
                    code.Dedent();
                }

                code.Line("}");
                break;
        }
    }

    // Copies a field of another record, `other` or the baseline, into this one.
    private void CopyField(GesSchemaPlanner.Code code, GesPlanField field, string other)
    {
        if (!field.Optional)
        {
            Copy(code, field.Value, Target(field.Base), Other(other, field.Base), other);
            return;
        }

        var node = N(field.Value.Node);
        code.Line($"const copy{node} = {Other(other, field.Base)};");
        code.Open($"if (copy{node} === undefined) {{");
        code.Line($"{Target(field.Base)} = undefined;");
        code.Close("} else {");
        code.Indent();
        code.Line($"let local{node}: {TypeName(field.Value)} = {Target(field.Base)} ?? {Zero(field.Value)};");
        Copy(code, field.Value, "local" + node, "copy" + node, other);
        code.Line($"{Target(field.Base)} = local{node};");
        code.Close();
    }

    // Copies b into a: immutable values by reference, records into a's own, lists and bytes as new arrays.
    private void Copy(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b, string ownerB)
    {
        switch (value.Encoding.Kind)
        {
            case GesLayoutKind.Schema:
                code.Line($"{a}.copyFrom({b});");
                break;
            case GesLayoutKind.List:
                code.Line($"{a} = {CopyList(value, b)};");
                break;
            case GesLayoutKind.Bytes:
                code.Line($"{a} = {b}.slice();");
                break;
            case GesLayoutKind.Flags:
                code.Line($"{a} = new Set({b});");
                break;
            case GesLayoutKind.Union:
                code.Line($"{a} = {b};");
                if (!value.Alternatives.Exists(alternative => alternative.Encoding.Kind != GesLayoutKind.Nothing)) break;
                code.Line($"switch ({a}) {{");
                foreach (var alternative in value.Alternatives)
                {
                    if (alternative.Encoding.Kind == GesLayoutKind.Nothing) continue;
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    Copy(code, alternative, Target(alternative.Base), Other(ownerB, alternative.Base), ownerB);
                    code.Line("break;");
                    code.Dedent();
                }

                code.Line("}");
                break;
            default:
                code.Line($"{a} = {b};");
                break;
        }
    }

    // A new array with copies of a list's elements.
    private string CopyList(GesPlanValue value, string list)
    {
        var element = value.Element!;
        var node = N(value.Node);
        if (value.Item is not null || element.Encoding.Kind == GesLayoutKind.Schema)
            return $"{list}.map((item{node}) => {{ const copy{node} = new {ElementName(value)}(); copy{node}.copyFrom(item{node}); return copy{node}; }})";
        return element.Encoding.Kind switch
        {
            GesLayoutKind.Bytes => $"{list}.map((item{node}) => item{node}.slice())",
            GesLayoutKind.Flags => $"{list}.map((item{node}) => new Set(item{node}))",
            _ => $"[...{list}]"
        };
    }

    // The value of an immutable quantized value: a quantized number or a Point, Vector, Box or Disc of quantized parts.
    private string QuantizedValue(GesPlanValue value, string expression)
    {
        var node = N(value.Node);
        switch (value.Encoding.Kind)
        {
            case GesLayoutKind.Quantized:
                return $"{_owner}.__value{node}({_owner}.__wire{node}({expression}, paths, at))";
            case GesLayoutKind.Point or GesLayoutKind.Vector:
            {
                var axes = new List<string>();
                foreach (var axis in new[] { "X", "Y", "Z" })
                {
                    var plan = value.Axes.Find(candidate => candidate.Base == axis);
                    var member = expression + "." + Member(axis);
                    axes.Add(plan is not null && Quantized(plan) ? QuantizedValue(plan, member) : member);
                }

                return $"new {(value.Encoding.Kind == GesLayoutKind.Point ? "GesPoint" : "GesVector")}({string.Join(", ", axes)})";
            }
            case GesLayoutKind.Box:
                return $"new GesBox({string.Join(", ", value.Corners.ConvertAll(corner => Quantized(corner) ? QuantizedValue(corner, expression + "." + Member(corner.Base)) : expression + "." + Member(corner.Base)))})";
            default:
            {
                // A Disc: its centre and radius; a block may leave out the radius, which then stays.
                var center = value.Corners.Find(part => part.Label == "center");
                var radius = value.Corners.Find(part => part.Label == "radius");
                var centerValue = center is not null && Quantized(center) ? QuantizedValue(center, expression + ".center") : expression + ".center";
                var radiusValue = radius is not null && Quantized(radius) ? QuantizedValue(radius, expression + ".radius") : expression + ".radius";
                return $"new GesDisc({centerValue}, {radiusValue})";
            }
        }
    }

    private void Quantize(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var node = N(value.Node);
        switch (value.Encoding.Kind)
        {
            case GesLayoutKind.Quantized or GesLayoutKind.Point or GesLayoutKind.Vector or GesLayoutKind.Box or GesLayoutKind.Disc:
                code.Line($"{target} = {QuantizedValue(value, target)};");
                break;
            case GesLayoutKind.Schema:
                code.Line($"{target}.__quantize(paths, at + {N(value.Node + 1)}{NextLevel(value)});");
                break;
            case GesLayoutKind.List:
                var element = value.Element!;
                if (value.Depth > 0) OpenLevels(code, value, target + ".length");
                code.Open($"for (let index{node} = 0; index{node} < {target}.length; index{node}++) {{");
                if (value.Item is not null) code.Line($"{target}[index{node}]!.__quantize(paths, at + {N(element.Node)}{ItemLevel(element)});");
                else if (element.Encoding.Kind == GesLayoutKind.Schema) code.Line($"{target}[index{node}]!.__quantize(paths, at + {N(element.Node + 1)}{NextLevel(element)});");
                else code.Line($"{target}[index{node}] = {QuantizedValue(element, $"{target}[index{node}]!")};");
                code.Close();
                if (value.Depth > 0) code.Close();
                break;
            case GesLayoutKind.Union:
                code.Line($"switch ({target}) {{");
                foreach (var alternative in value.Alternatives)
                {
                    if (!Quantized(alternative)) continue;
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    Quantize(code, alternative, Target(alternative.Base));
                    code.Line("break;");
                    code.Dedent();
                }

                code.Line("}");
                break;
        }
    }

    // A Point without axes, the centre of a Disc whose block names only the radius, which transmits nothing.
    private static bool Empty(GesPlanValue value) => value.Encoding.Kind == GesLayoutKind.Point && value.Axes.Count == 0;

    // Whether quantizing changes anything below a value: a quantized number, or a record, which may hold one.
    private static bool Quantized(GesPlanValue value) => value.Encoding.Kind switch
    {
        GesLayoutKind.Schema => true,
        GesLayoutKind.Quantized => true,
        GesLayoutKind.Point or GesLayoutKind.Vector => value.Axes.Exists(Quantized),
        GesLayoutKind.Box or GesLayoutKind.Disc => value.Corners.Exists(Quantized),
        GesLayoutKind.Union => value.Alternatives.Exists(Quantized),
        GesLayoutKind.List => value.Item is not null || Quantized(value.Element!),
        _ => false
    };

    // The delta of a packed record: a change bit and, when the record differs, all of its fields.
    private void PackedDeltas(GesSchemaPlanner.Code code)
    {
        var name = _owner;
        code.Blank();
        code.Line("/**");
        code.Line(" * Writes the delta against a baseline: a change bit and, when the records differ, the record's fields.");
        code.Line(" * @returns The number of bytes written.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.");
        code.Line(" */");
        code.Open($"writeDelta(baseline: {name}, buffer: Uint8Array): number {{");
        code.Line("const writer = new GesBitWriter(buffer);");
        code.Line("this.__writeDelta(baseline, writer);");
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Counts the bytes that `writeDelta` writes against a baseline, without writing them.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
        code.Line(" */");
        code.Open($"deltaEncodedByteCount(baseline: {name}): number {{");
        code.Line("const writer = GesBitWriter.counting();");
        code.Line("this.__writeDelta(baseline, writer);");
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Writes the delta against a baseline into a new array of its exact size.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
        code.Line(" */");
        code.Open($"deltaEncoded(baseline: {name}): Uint8Array {{");
        code.Line("const buffer = new Uint8Array(this.deltaEncodedByteCount(baseline));");
        code.Line("this.writeDelta(baseline, buffer);");
        code.Line("return buffer;");
        code.Close();
        code.Blank();
        code.Open($"private __writeDelta(baseline: {name}, writer: GesBitWriter): void {{");
        code.Line($"const paths = {name}.__paths;");
        code.Open("if (this.__same(baseline, paths, 0)) {");
        code.Line("writer.write(0, 1);");
        code.Close("} else {");
        code.Indent();
        code.Line("writer.write(1, 1);");
        code.Line("this.__writeFields(writer, paths, 0);");
        code.Close();
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Reads a delta against a baseline into this instance. After an error its values are unspecified.");
        code.Line(" * @returns The number of bytes the delta occupies.");
        code.Line(" * @throws {@link GesWireError} when the data is no valid delta, such as a record equal to the baseline.");
        code.Line(" */");
        code.Open($"readDelta(data: Uint8Array, baseline: {name}, byteLimit: number = Number.MAX_SAFE_INTEGER): number {{");
        code.Line("if (this === baseline) throw new GesWireError(GesWireError.overlappingBuffers, \"\");");
        code.Line("const reader = new GesBitReader(data, byteLimit);");
        code.Line($"const paths = {name}.__paths;");
        code.Open("if (reader.read(1, \"\") === 0) {");
        code.Line("this.copyFrom(baseline);");
        code.Close("} else {");
        code.Indent();
        code.Line("this.__readFields(reader, paths, 0);");
        code.Line("if (this.__same(baseline, paths, 0)) throw new GesWireError(GesWireError.invalidDelta, \"\");");
        code.Close();
        code.Line("return reader.finish();");
        code.Close();
    }

    private void Deltas(GesSchemaPlanner.Code code, GesPlanType type)
    {
        var name = _owner;
        var key = type.Fields.Count > 0 && type.Fields[0].Key ? type.Fields[0] : null;
        var body = new List<string>();
        if (key is not null && GesSchemaPlanner.TextKey(type))
        {
            // A Text key compares and is written as its UTF-8 bytes.
            body.Add($"const paths = {name}.__paths;");
            body.Add("const key = this.__key(paths, 0);");
            body.Add("if (GesWireRules.compareBytes(key, baseline.__key(paths, 0)) !== 0) throw new GesWireError(GesWireError.keyMismatch, paths[0]!);");
            body.Add($"writer.write(key.length, {N(key.Value.Encoding.Width)});");
            body.Add("writer.writeBytes(key);");
        }
        else if (key is not null)
        {
            body.Add($"const paths = {name}.__paths;");
            body.Add($"const key = {name}.__wire0({Target(key.Base)}, paths, 0);");
            body.Add($"if (key !== {name}.__wire0({Other("baseline", key.Base)}, paths, 0)) throw new GesWireError(GesWireError.keyMismatch, paths[0]!);");
            body.Add($"writer.write(key, {N(key.Value.Encoding.Width)});");
        }

        body.Add($"this.__writeDelta(baseline, writer, {name}.__paths, 0, true);");
        code.Blank();
        code.Line("/**");
        code.Line(" * Writes what differs from a baseline, the full record the receiver holds; `maxByteCount` bytes always suffice.");
        code.Line(" * @returns The number of bytes written.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field, the keys differ, or the buffer is too small.");
        code.Line(" */");
        code.Open($"writeDelta(baseline: {name}, buffer: Uint8Array): number {{");
        code.Line("const writer = new GesBitWriter(buffer);");
        foreach (var line in body) code.Line(line);
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Counts the bytes that `writeDelta` writes against a baseline, without writing them.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field or the keys differ.");
        code.Line(" */");
        code.Open($"deltaEncodedByteCount(baseline: {name}): number {{");
        code.Line("const writer = GesBitWriter.counting();");
        foreach (var line in body) code.Line(line);
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Writes what differs from a baseline into a new array of its exact size.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field or the keys differ.");
        code.Line(" */");
        code.Open($"deltaEncoded(baseline: {name}): Uint8Array {{");
        code.Line("// A delta writes some bits it drops again, so the buffer takes every byte the writing reaches.");
        code.Line("const writer = GesBitWriter.counting();");
        foreach (var line in body) code.Line(line);
        code.Line("const count = writer.finish();");
        code.Line("const buffer = new Uint8Array(writer.requiredByteCount);");
        code.Line("this.writeDelta(baseline, buffer);");
        code.Line("return buffer.length === count ? buffer : buffer.slice(0, count);");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line(" * Reads a delta against a baseline into this instance. After an error its values are unspecified.");
        code.Line(" * @param data - The delta; it may continue after it.");
        code.Line(" * @param baseline - The baseline, another instance.");
        code.Line(" * @param byteLimit - An optional limit on the bytes of this delta.");
        code.Line(" * @returns The number of bytes the delta occupies.");
        code.Line(" * @throws {@link GesWireError} when the data is no valid delta for this baseline.");
        code.Line(" */");
        code.Open($"readDelta(data: Uint8Array, baseline: {name}, byteLimit: number = Number.MAX_SAFE_INTEGER): number {{");
        code.Line("if (this === baseline) throw new GesWireError(GesWireError.overlappingBuffers, \"\");");
        code.Line("const reader = new GesBitReader(data, byteLimit);");
        if (key is not null && GesSchemaPlanner.TextKey(type))
        {
            code.Line($"const paths = {name}.__paths;");
            code.Line($"const key = {name}.__readKey(reader, paths, 0);");
            code.Line("if (GesWireRules.compareBytes(key, baseline.__key(paths, 0)) !== 0) throw new GesWireError(GesWireError.invalidDelta, paths[0]!);");
        }
        else if (key is not null)
        {
            code.Line($"const paths = {name}.__paths;");
            code.Line($"const key = {name}.__read0(reader, paths, 0);");
            code.Line($"if (key !== {name}.__wire0({Other("baseline", key.Base)}, paths, 0)) throw new GesWireError(GesWireError.invalidDelta, paths[0]!);");
        }

        code.Line($"this.__readDelta(baseline, reader, {name}.__paths, 0, true);");
        code.Line("return reader.finish();");
        code.Close();
        RecordDeltas(code, type);
    }

    // The changed fields of a record inside another one, or of the root, whose key its delta names.
    private void RecordDeltas(GesSchemaPlanner.Code code, GesPlanType type)
    {
        var name = _owner;
        var key = type.Fields.Count > 0 && type.Fields[0].Key ? type.Fields[0] : null;
        var count = N(type.Fields.Count);
        var counted = key is null ? count : $"top ? {N(type.Fields.Count - 1)} : {count}";
        var parameters = $"baseline: {name}, writer: GesBitWriter, paths: readonly string[], at: number, top: boolean{LevelParameter(type)}";
        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__writeDelta", parameters, ": boolean", inner =>
        {
            if (type.Fields.Count == 0)
            {
                // A schema without fields has no change bits and never changes.
                inner.Line("return false;");
                return;
            }

            inner.Line("const first = writer.bitPosition;");
            inner.Line($"let left = {counted};");
            inner.Open("while (left > 0) {");
            inner.Line("writer.write(0, left < 32 ? left : 32);");
            inner.Line("left -= 32;");
            inner.Close();
            inner.Line("let changed = false;");
            inner.Line("let ordinal = 0;");
            foreach (var field in type.Fields)
            {
                var node = N(field.Value.Node);
                inner.Open(field.Key ? "if (!top) {" : "{");
                inner.Line($"let set{node} = false;");
                DeltaField(inner, field, $"set{node}");
                inner.Open($"if (set{node}) {{");
                inner.Line("writer.setBit(first + ordinal);");
                inner.Line("changed = true;");
                inner.Close();
                inner.Line("ordinal++;");
                inner.Close();
            }

            inner.Line("return changed;");
        });
        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__readDelta", parameters.Replace("writer: GesBitWriter", "reader: GesBitReader"), ": boolean", inner =>
        {
            if (type.Fields.Count == 0)
            {
                inner.Line("return false;");
                return;
            }

            inner.Line($"const fieldCount = {counted};");
            inner.Line("reader.require(fieldCount, at === 0 ? \"\" : paths[at - 1]!);");
            inner.Line("const changeBits = reader.bitPosition;");
            inner.Line("reader.seek(changeBits + fieldCount);");
            inner.Line("let changed = false;");
            inner.Line("let ordinal = 0;");
            foreach (var field in type.Fields)
            {
                var node = N(field.Value.Node);
                inner.Open(field.Key ? "if (!top) {" : "{");
                inner.Line($"const payload{node} = reader.bitPosition;");
                inner.Line("reader.seek(changeBits + ordinal);");
                inner.Line($"const set{node} = reader.read(1, {Path(field.Value)}) === 1;");
                inner.Line($"reader.seek(payload{node});");
                inner.Open($"if (set{node}) {{");
                ReadDeltaField(inner, field);
                inner.Line("changed = true;");
                inner.Close("} else {");
                inner.Indent();
                CopyField(inner, field, "baseline");
                inner.Close();
                inner.Line("ordinal++;");
                if (!field.Key)
                {
                    inner.Close();
                    continue;
                }

                // Without a change bit the key equals the baseline's: the caller has compared it, or it identifies a list element.
                inner.Close("} else {");
                inner.Indent();
                if (field.Value.Encoding.Kind == GesLayoutKind.Text)
                {
                    inner.Line("baseline.__key(paths, at);");
                    inner.Line($"{Target(field.Base)} = {Other("baseline", field.Base)};");
                }
                else inner.Line($"{Target(field.Base)} = {name}.__value0({name}.__wire0({Other("baseline", field.Base)}, paths, at));");
                inner.Close();
            }

            inner.Line("return changed;");
        });
    }

    private void DeltaField(GesSchemaPlanner.Code code, GesPlanField field, string set)
    {
        if (!field.Optional)
        {
            DeltaPayload(code, field.Value, Target(field.Base), Other("baseline", field.Base), set);
            return;
        }

        var node = N(field.Value.Node);
        code.Line($"const a{node} = {Target(field.Base)};");
        code.Line($"const b{node} = {Other("baseline", field.Base)};");
        code.Open($"if ((a{node} === undefined) !== (b{node} === undefined)) {{");
        code.Line($"writer.write(a{node} !== undefined ? 1 : 0, 1);");
        code.Open($"if (a{node} !== undefined) {{");
        Write(code, field.Value, "a" + node);
        code.Close();
        code.Line($"{set} = true;");
        code.Close($"}} else if (a{node} !== undefined && b{node} !== undefined) {{");
        code.Indent();
        code.Line($"const presence{node} = writer.bitPosition;");
        code.Line("writer.write(1, 1);");
        DeltaPayload(code, field.Value, "a" + node, "b" + node, set);
        code.Line($"if (!{set}) writer.rewind(presence{node});");
        code.Close();
    }

    private void DeltaPayload(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b, string set)
    {
        var encoding = value.Encoding;
        var node = N(value.Node);
        var width = N(encoding.Width);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Boolean:
                code.Line($"if ({a} !== {b}) {set} = true;");
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags:
            case GesLayoutKind.Temporal when GesTemporalPlan.IsScalar(value):
                code.Open("{");
                code.Line($"const value{node} = {_owner}.__wire{node}({a}, paths, at);");
                code.Line($"const held{node} = {_owner}.__wire{node}({b}, paths, at);");
                code.Open($"if (value{node} !== held{node}) {{");
                if (encoding.DeltaRange == 0) code.Line(WriteWire(value, "value" + node));
                else
                {
                    CheckDeltaRange(value);
                    code.Line($"GesWireRules.writeDeltaRange(writer, value{node}, held{node}, {Unsigned(encoding.MaxIndex)}, {(encoding.Wrapping ? "true" : "false")}, "
                        + $"{Unsigned(encoding.DeltaRange)}, {N(encoding.DeltaWidth)}, {width});");
                }

                code.Line($"{set} = true;");
                code.Close();
                code.Close();
                break;
            case GesLayoutKind.List when encoding.Keyed:
                code.Line($"if ({_owner}.__writeKeyed{node}({a}, {b}, writer, paths, at{Level(value)})) {set} = true;");
                break;
            case GesLayoutKind.Handle:
                HandleDelta(code, value, a, b, set);
                break;
            case GesLayoutKind.Text or GesLayoutKind.Bytes or GesLayoutKind.List:
                code.Open($"if (!{_owner}.__same{node}({a}, {b}, paths, at{Level(value)})) {{");
                Write(code, value, a);
                code.Line($"{set} = true;");
                code.Close();
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                code.Open("{");
                code.Line($"const first{node} = writer.bitPosition;");
                code.Line($"writer.write(0, {N(value.Axes.Count)});");
                for (var index = 0; index < value.Axes.Count; index++)
                {
                    var axis = value.Axes[index];
                    code.Open("{");
                    code.Line($"let set{N(axis.Node)} = false;");
                    DeltaPayload(code, axis, a + "." + Member(axis.Base), b + "." + Member(axis.Base), $"set{N(axis.Node)}");
                    code.Open($"if (set{N(axis.Node)}) {{");
                    code.Line($"writer.setBit(first{node} + {N(index)});");
                    code.Line($"{set} = true;");
                    code.Close();
                    code.Close();
                }

                foreach (var axis in GesSchemaPlanner.Omitted(value)) code.Line($"if ({a}.{Member(axis)} !== 0) {Throw("typeMismatch", value)}");
                code.Line($"if (!{set}) writer.rewind(first{node});");
                code.Close();
                break;
            case GesLayoutKind.Box or GesLayoutKind.Disc or GesLayoutKind.Temporal:
                // A nested delta of the corners, each one of a Point, or of a disc's centre and radius, or of a Duration's parts.
                code.Open("{");
                code.Line($"const first{node} = writer.bitPosition;");
                code.Line($"writer.write(0, {N(value.Corners.Count)});");
                for (var index = 0; index < value.Corners.Count; index++)
                {
                    var corner = value.Corners[index];
                    if (Empty(corner))
                    {
                        // A centre without axes transmits nothing: its change bit stays clear, and it must lie at the origin.
                        foreach (var axis in GesSchemaPlanner.Omitted(corner)) code.Line($"if ({a}.{Member(corner.Base)}.{Member(axis)} !== 0) {Throw("typeMismatch", corner)}");
                        continue;
                    }

                    code.Open("{");
                    code.Line($"let set{N(corner.Node)} = false;");
                    DeltaPayload(code, corner, a + "." + Member(corner.Base), b + "." + Member(corner.Base), $"set{N(corner.Node)}");
                    code.Open($"if (set{N(corner.Node)}) {{");
                    code.Line($"writer.setBit(first{node} + {N(index)});");
                    code.Line($"{set} = true;");
                    code.Close();
                    code.Close();
                }

                if (value.Encoding.Kind == GesLayoutKind.Disc && value.Corners.Count == 1) code.Line($"if ({a}.radius !== 0) {Throw("typeMismatch", value)}");
                foreach (var excluded in GesTemporalPlan.IsDuration(value) ? GesTemporalPlan.Excluded(value) : []) code.Line($"if ({a}.{Member(excluded)} !== 0) {Throw("outOfRange", value)}");
                code.Line($"if (!{set}) writer.rewind(first{node});");
                code.Close();
                break;
            case GesLayoutKind.Schema when value.Packed is not null:
                // A packed record changes as a whole: its fields follow the change bit.
                code.Open($"if (!{a}.__same({b}, paths, at + {N(value.Node + 1)})) {{");
                Write(code, value, a);
                code.Line($"{set} = true;");
                code.Close();
                break;
            case GesLayoutKind.Schema:
                code.Open("{");
                code.Line($"const start{node} = writer.bitPosition;");
                code.Open($"if ({a}.__writeDelta({b}, writer, paths, at + {N(value.Node + 1)}, false{NextLevel(value)})) {{");
                code.Line($"{set} = true;");
                code.Close("} else {");
                code.Line($"    writer.rewind(start{node});");
                code.Line("}");
                code.Close();
                break;
            case GesLayoutKind.Union:
                code.Open($"if ({a} !== {b}) {{");
                Write(code, value, a);
                code.Line($"{set} = true;");
                code.Close("} else {");
                code.Indent();
                code.Line($"const entry{node} = writer.bitPosition;");
                code.Line($"switch ({a}) {{");
                for (var index = 0; index < value.Alternatives.Count; index++)
                {
                    var alternative = value.Alternatives[index];
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    code.Line($"writer.write({N(index)}, {width});");
                    if (alternative.Encoding.Kind != GesLayoutKind.Nothing) DeltaPayload(code, alternative, Target(alternative.Base), Other("baseline", alternative.Base), set);
                    code.Line("break;");
                    code.Dedent();
                }

                code.Line("}");
                code.Line($"if (!{set}) writer.rewind(entry{node});");
                code.Close();
                break;
        }
    }

    // The range form of a delta works on number indices; an index beyond 2^53 − 1 with one is not supported.
    private void CheckDeltaRange(GesPlanValue value)
    {
        if (WireIsBig(value))
            throw new GesGeneratorException(GesGeneratorException.Unsupported, $"TypeScript code does not support `delta within` on the field '{value.Base}', whose indices exceed 2^53 - 1.");
    }

    private void ReadDeltaField(GesSchemaPlanner.Code code, GesPlanField field)
    {
        if (!field.Optional)
        {
            ReadDeltaPayload(code, field.Value, Target(field.Base), Other("baseline", field.Base));
            return;
        }

        var node = N(field.Value.Node);
        var type = TypeName(field.Value);
        code.Line($"const present{node} = reader.read(1, {Path(field.Value)}) === 1;");
        code.Line($"const stored{node} = {Other("baseline", field.Base)};");
        code.Line($"if (!present{node} && stored{node} === undefined) {Throw("invalidDelta", field.Value)}");
        code.Open($"if (present{node} && stored{node} !== undefined) {{");
        code.Line($"let local{node}: {type} = {Target(field.Base)} ?? {Zero(field.Value)};");
        ReadDeltaPayload(code, field.Value, "local" + node, "stored" + node);
        code.Line($"{Target(field.Base)} = local{node};");
        code.Close($"}} else if (present{node}) {{");
        code.Indent();
        code.Line($"let local{node}: {type} = {Target(field.Base)} ?? {Zero(field.Value)};");
        code.Line($"if (local{node} === stored{node}) local{node} = {Zero(field.Value)};");
        Read(code, field.Value, "local" + node);
        code.Line($"{Target(field.Base)} = local{node};");
        code.Close("} else {");
        code.Line($"    {Target(field.Base)} = undefined;");
        code.Line("}");
    }

    private void ReadDeltaPayload(GesSchemaPlanner.Code code, GesPlanValue value, string a, string b)
    {
        var encoding = value.Encoding;
        var node = N(value.Node);
        var width = N(encoding.Width);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Boolean:
                code.Line($"{a} = !{b};");
                break;
            case GesLayoutKind.Handle:
                ReadHandleDelta(code, value, a, b);
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags when encoding.DeltaRange == 0:
            case GesLayoutKind.Temporal when GesTemporalPlan.IsScalar(value):
                code.Open("{");
                code.Line($"const held{node} = {_owner}.__wire{node}({b}, paths, at);");
                code.Line($"const value{node} = {_owner}.__read{node}(reader, paths, at);");
                code.Line($"if (value{node} === held{node}) {Throw("invalidDelta", value)}");
                code.Line($"{a} = {_owner}.__value{node}(value{node});");
                code.Close();
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized:
                CheckDeltaRange(value);
                code.Line($"{a} = {_owner}.__value{node}(");
                code.Line($"    GesWireRules.readDeltaRange(reader, {_owner}.__wire{node}({b}, paths, at), {Unsigned(encoding.MaxIndex)}, {(encoding.Wrapping ? "true" : "false")}, "
                    + $"{Unsigned(encoding.DeltaRange)}, {N(encoding.DeltaWidth)}, {width}, {Path(value)}),");
                code.Line(");");
                break;
            case GesLayoutKind.List when encoding.Keyed:
                code.Line($"{a} = {_owner}.__readKeyed{node}({b}, reader, paths, at{Level(value)});");
                break;
            case GesLayoutKind.Text or GesLayoutKind.Bytes or GesLayoutKind.List:
                Read(code, value, a);
                code.Line($"if ({_owner}.__same{node}({a}, {b}, paths, at{Level(value)})) {Throw("invalidDelta", value)}");
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
            {
                code.Open("{");
                code.Line($"reader.require({N(value.Axes.Count)}, {Path(value)});");
                code.Line($"const bits{node} = reader.bitPosition;");
                code.Line($"reader.seek(bits{node} + {N(value.Axes.Count)});");
                code.Line($"let changed{node} = false;");
                var axes = new List<string>();
                for (var index = 0; index < value.Axes.Count; index++)
                {
                    var axis = value.Axes[index];
                    var axisNode = N(axis.Node);
                    var local = Member(axis.Base) + axisNode;
                    code.Line($"let {local} = {b}.{Member(axis.Base)};");
                    code.Open("{");
                    code.Line($"const payload{axisNode} = reader.bitPosition;");
                    code.Line($"reader.seek(bits{node} + {N(index)});");
                    code.Line($"const set{axisNode} = reader.read(1, {Path(axis)}) === 1;");
                    code.Line($"reader.seek(payload{axisNode});");
                    code.Open($"if (set{axisNode}) {{");
                    ReadDeltaPayload(code, axis, local, $"{b}.{Member(axis.Base)}");
                    code.Line($"changed{node} = true;");
                    code.Close();
                    code.Close();
                }

                foreach (var axis in new[] { "X", "Y", "Z" })
                {
                    var plan = value.Axes.Find(candidate => candidate.Base == axis);
                    axes.Add(plan is null ? "0" : Member(axis) + N(plan.Node));
                }

                while (axes.Count > 0 && axes[axes.Count - 1] == "0") axes.RemoveAt(axes.Count - 1);
                code.Line($"if (!changed{node}) {Throw("invalidDelta", value)}");
                code.Line($"{a} = new {(encoding.Kind == GesLayoutKind.Point ? "GesPoint" : "GesVector")}({string.Join(", ", axes)});");
                code.Close();
                break;
            }
            case GesLayoutKind.Box or GesLayoutKind.Disc or GesLayoutKind.Temporal:
                // The corners start as the baseline's; the box orders what the delta changes. A disc takes its centre and radius
                // likewise, and a Duration its parts.
                code.Open("{");
                code.Line($"reader.require({N(value.Corners.Count)}, {Path(value)});");
                code.Line($"const bits{node} = reader.bitPosition;");
                code.Line($"reader.seek(bits{node} + {N(value.Corners.Count)});");
                code.Line($"let changed{node} = false;");
                for (var index = 0; index < value.Corners.Count; index++)
                {
                    var corner = value.Corners[index];
                    var cornerNode = N(corner.Node);
                    code.Line($"{(Empty(corner) ? "const" : "let")} {corner.Label}{node} = {b}.{Member(corner.Base)};");
                    if (Empty(corner))
                    {
                        // A centre without axes never changes, so its change bit must be clear in the canonical delta.
                        code.Open("{");
                        code.Line($"const payload{cornerNode} = reader.bitPosition;");
                        code.Line($"reader.seek(bits{node} + {N(index)});");
                        code.Line($"if (reader.read(1, {Path(corner)}) === 1) {Throw("invalidDelta", corner)}");
                        code.Line($"reader.seek(payload{cornerNode});");
                        code.Close();
                        continue;
                    }

                    code.Open("{");
                    code.Line($"const payload{cornerNode} = reader.bitPosition;");
                    code.Line($"reader.seek(bits{node} + {N(index)});");
                    code.Line($"const set{cornerNode} = reader.read(1, {Path(corner)}) === 1;");
                    code.Line($"reader.seek(payload{cornerNode});");
                    code.Open($"if (set{cornerNode}) {{");
                    ReadDeltaPayload(code, corner, corner.Label + node, b + "." + Member(corner.Base));
                    code.Line($"changed{node} = true;");
                    code.Close();
                    code.Close();
                }

                code.Line($"if (!changed{node}) {Throw("invalidDelta", value)}");
                if (encoding.Kind == GesLayoutKind.Temporal)
                {
                    // Nonzero parts of different signs are no Duration.
                    if (GesTemporalPlan.MixedSigns(value, node) is { } mixed) code.Line($"if ({mixed}) {Throw("outOfRange", value)}");
                    code.Line($"{a} = new GesDuration({GesTemporalPlan.Parts(value, node)});");
                }
                else if (encoding.Kind == GesLayoutKind.Disc)
                {
                    var hasRadius = value.Corners.Exists(part => part.Label == "radius");
                    code.Line($"{a} = new GesDisc(center{node}, {(hasRadius ? "radius" + node : "0")});");
                }
                else code.Line($"{a} = new GesBox(lower{node}, upper{node});");
                code.Close();
                break;
            case GesLayoutKind.Schema when value.Packed is not null:
                code.Line($"if ({a} === {b}) {a} = new {TypeName(value)}();");
                Read(code, value, a);
                code.Line($"if ({a}.__same({b}, paths, at + {N(value.Node + 1)})) {Throw("invalidDelta", value)}");
                break;
            case GesLayoutKind.Schema:
                code.Line($"if ({a} === {b}) {a} = new {TypeName(value)}();");
                code.Line($"if (!{a}.__readDelta({b}, reader, paths, at + {N(value.Node + 1)}, false{NextLevel(value)})) {Throw("invalidDelta", value)}");
                break;
            case GesLayoutKind.Union:
                code.Open("{");
                code.Line($"const choice{node} = reader.read({width}, {Path(value)});");
                if ((ulong)value.Alternatives.Count - 1 < Full(encoding.Width)) code.Line($"if (choice{node} > {N(value.Alternatives.Count - 1)}) {Throw("invalidIndex", value)}");
                code.Line($"const selected{node} = ([{string.Join(", ", value.Alternatives.ConvertAll(alternative => Quote(Member(alternative.Label))))}] as const)[choice{node}]!;");
                code.Line($"const same{node} = selected{node} === {b};");
                code.Line($"{a} = selected{node};");
                code.Line($"switch (selected{node}) {{");
                foreach (var alternative in value.Alternatives)
                {
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    if (alternative.Encoding.Kind == GesLayoutKind.Nothing) code.Line($"if (same{node}) {Throw("invalidDelta", alternative)}");
                    else
                    {
                        code.Open($"if (same{node}) {{");
                        ReadDeltaPayload(code, alternative, Target(alternative.Base), Other("baseline", alternative.Base));
                        code.Close("} else {");
                        code.Indent();
                        if (alternative.Encoding.Kind == GesLayoutKind.Schema)
                            code.Line($"if ({Target(alternative.Base)} === {Other("baseline", alternative.Base)}) {Target(alternative.Base)} = new {TypeName(alternative)}();");
                        Read(code, alternative, Target(alternative.Base));
                        code.Close();
                    }

                    code.Line("break;");
                    code.Dedent();
                }

                code.Line("}");
                code.Close();
                break;
        }
    }

    // A static comparison per Text, Bytes and List, which deltas use to decide whether the value changed.
    private void SameHelper(GesSchemaPlanner.Code code, GesPlanValue value)
    {
        if (value.Encoding.Kind is GesLayoutKind.Text or GesLayoutKind.Bytes or GesLayoutKind.List)
        {
            var type = TypeName(value);
            code.Blank();
            code.Line("/** @internal */");
            Function(code, $"static __same{N(value.Node)}", $"a: {type}, b: {type}, paths: readonly string[], at: number{(value.Depth > 0 ? ", level: number" : "")}", ": boolean", inner =>
            {
                Same(inner, value, "a", "b", "this", "other");
                inner.Line("return true;");
            });
        }

        foreach (var alternative in value.Alternatives) SameHelper(code, alternative);
    }
}
