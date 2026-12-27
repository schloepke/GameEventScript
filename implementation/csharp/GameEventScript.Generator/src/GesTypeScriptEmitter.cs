// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// Writes TypeScript ES modules for strict compilers: an exported class per schema, message and message set with properties in
// wire order and write and read over the runtime's bit primitives, constants inlined as literals. Integers are `number`s where
// their range lies within ±(2^53 − 1) and `bigint`s otherwise, handle ids and parts always; fractional numbers are `number`s.
// Nested declarations of a record stand at file level as `<Record>_<Name>`, since ES modules have no nested types. Records
// are classes throughout: a read reuses nested records and allocates new Lists, Points, Boxes and Discs, which are immutable.
internal sealed partial class GesTypeScriptEmitter
{
    // Reserved words of ECMAScript and TypeScript, which no namespace component of a file name may take.
    internal static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum", "export", "extends",
        "false", "finally", "for", "function", "if", "implements", "import", "in", "instanceof", "interface", "let", "new", "null", "package",
        "private", "protected", "public", "return", "static", "super", "switch", "this", "throw", "true", "try", "typeof", "var", "void", "while",
        "with", "yield"
    };

    // Members of every generated record; a field of such a name collides.
    private static readonly string[] Reserved =
    [
        "schemaHash", "bindingHash", "maxByteCount", "write", "read", "readKey", "encoded", "encodedByteCount", "writeDelta", "deltaEncoded", "deltaEncodedByteCount",
        "readDelta", "wireEquals", "copyFrom", "quantize", "constructor"
    ];

    // Static members that every class has; a schema constant of such a name collides.
    private static readonly string[] StaticReserved = ["name", "length", "prototype", "caller", "arguments"];

    // The largest integer a binary64 holds exactly, together with every smaller one.
    private static readonly BigInteger MaxSafe = (BigInteger.One << 53) - 1;

    private readonly GesSchemaLayout _layout;

    // The handle parts whose integers are bigints whatever their range: ids, parts and revisions.
    private readonly HashSet<GesPlanValue> _big = [];

    // The file-level names declared so far, with their origin, against which every new one is checked.
    private readonly Dictionary<string, string> _declared = new(StringComparer.Ordinal);

    // The class whose members the code being written belongs to.
    private string _owner = "";

    // The translator of computed fields, set where the layout has any.
    private GesComputedEmitter? _computed;

    // The helper of computed fields, which a generation declares once.
    internal const string ComputedHelper = "GesComputed";

    private GesTypeScriptEmitter(GesSchemaLayout layout) => _layout = layout;

    // Options that TypeScript wire code does not support in this version.
    internal static void CheckWireOptions(GesSchemaGenerateOptions options)
    {
        if (options.Values) throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript wire code converts to GES values through its models; generate them with --model.");
        if (options.Models is not null) throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript wire code declares its own types; --models concerns C# and Swift.");
        if (options.SchemaSet is not null || options.UseSchemaSet is not null)
            throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript code embeds no schema sources; schema sets concern C# and Swift.");
        if (options.Imports.Count > 0) throw new GesGeneratorException(GesGeneratorException.Usage, "--import concerns Swift; TypeScript files import what they use.");
        if (options.CheckedExclusivity) throw new GesGeneratorException(GesGeneratorException.Usage, "Checked exclusivity concerns Swift classes.");
    }

    internal static GesCodeDocument Emit(GesSchemaLayout layout, List<GesPlanType> types, GesSchemaGenerateOptions options, string? networkLayout = null)
    {
        var emitter = new GesTypeScriptEmitter(layout);
        // Visibility rules use the helper of computed fields as computed fields do.
        var rules = GesRulePlan.All(layout, types);
        var computed = layout.Types.Exists(type => type.Computed.Length > 0) || rules.Count > 0;
        if (computed) emitter._computed = GesSchemaPlanner.ComputedTypeScript(types, ComputedHelper, emitter.IsBig);
        var document = new GesCodeDocument
        {
            Header = GesSchemaPlanner.Header(layout),
            Space = GesSchemaPlanner.Namespace(options.Namespace, Keywords),
            TypeScript = true,
            Holds = "schema",
            Parameters = layout.Parameters.Count > 0
        };
        var handles = layout.Handles.ConvertAll(handle => handle.Model);
        foreach (var handle in layout.Handles)
            document.Units.Add(new GesCodeUnit(GesModelPlanner.HandleName(handle.Name), code => GesTypeScriptHandles.Handle(code, handles, handle.Model, emitter.Declare), handle: handle.Name));
        foreach (var type in types)
        {
            document.Units.Add(new GesCodeUnit(type.Name, code =>
            {
                if (type.Kind == GesSchemaKind.Messages) emitter.MessageSet(code, type);
                else emitter.Record(code, type, type.Name);
            }));
        }

        var sets = GesSchemaPlanner.TagSets(types, "");
        foreach (var (name, tags) in sets) document.Units.Add(new GesCodeUnit(name, code => emitter.TagSet(code, name, tags, $"the tag set :{name}", "The tag set `:" + name + "`")));
        foreach (var network in layout.Networks)
            document.Units.Add(new GesCodeUnit(network.Name, code => emitter.Network(code, network, types, networkLayout!)));
        var topLevel = GesSchemaPlanner.TopLevel(types, sets, layout.Networks);
        foreach (var handle in layout.Handles) topLevel.Add(GesModelPlanner.HandleName(handle.Name));
        if (computed)
        {
            var values = emitter._computed!.NeedsValues(types.FindAll(type => !type.IsItem).ConvertAll(type => (type.Name, type.Layout.Computed)));
            foreach (var network in layout.Networks)
                foreach (var (_, rule) in emitter.Rules(network, types)) values |= emitter._computed.IsDynamic(rule);
            var expressions = types.ConvertAll(type => type.Layout.Computed);
            expressions.Add(rules.ConvertAll(rule => rule.Rule).ToArray());
            document.Units.Add(new GesCodeUnit("", code =>
            {
                emitter.Declare(ComputedHelper, "the helper of computed fields");
                if (values) emitter.Declare(ComputedHelper + "Value", "the values of computed fields");
                GesComputedLibrary.WriteTypeScript(code, ComputedHelper, values, GesComputedEmitter.UsesMath(expressions), GesComputedEmitter.UsesSpatial(expressions), GesComputedEmitter.UsesIntegers(expressions),
                    temporal: GesComputedEmitter.UsesTemporal(expressions));
            }));
        }

        CheckTopLevel(topLevel);
        return document;
    }

    // The names beside the records must not hide what generated code imports or the global objects it names.
    internal static void CheckTopLevel(ICollection<string> names)
    {
        GesSchemaPlanner.CheckTopLevel(names, swift: false);
        foreach (var name in names)
        {
            if (Array.IndexOf(Globals, name) >= 0)
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The type '{name}' takes the name of a JavaScript global that generated code uses.");
            foreach (var imported in GesCodeFiles.TypeScriptImported())
                if (name == imported)
                    throw new GesGeneratorException(GesGeneratorException.NameCollision, $"The type '{name}' takes a name of the runtime types that generated code imports.");
        }
    }

    // The global objects and types that generated code names, which a declaration of the module would hide.
    private static readonly string[] Globals =
    [
        "Array", "BigInt", "Boolean", "Error", "Infinity", "Map", "NaN", "Number", "Object", "ReadonlyArray", "ReturnType", "Set", "String", "Symbol",
        "Uint8Array", "globalThis", "undefined"
    ];

    // Declares a file-level name, failing when another declaration has it.
    internal void Declare(string name, string origin)
    {
        if (_declared.TryGetValue(name, out var first))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"{Capital(first)} and {origin} are both generated as the TypeScript declaration '{name}'.");
        _declared.Add(name, origin);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static string Member(string pascal) => GesSchemaPlanner.Camel(pascal);

    private static string Kind(GesPlanType type) => type.Kind == GesSchemaKind.Message ? "message" : "schema";

    // A message name stands without the colon that marks schemas.
    private static string Written(GesPlanType type) => type.Kind == GesSchemaKind.Message ? type.Layout.Declared : ":" + type.Layout.Declared;

    // A record: its constants, its paths, its fields, its methods and, after it, its nested declarations at file level.
    private void Record(GesSchemaPlanner.Code code, GesPlanType type, string name)
    {
        var names = new List<(string, string)>();
        if (!type.IsItem)
            foreach (var reserved in Reserved) names.Add((reserved, "the generated member " + reserved));
        else names.Add(("constructor", "the generated member constructor"));
        FieldNames(type, names);
        foreach (var (tag, tagName, _) in type.Tags) names.Add((GesSchemaPlanner.Camel(tagName), "the tag #" + tag));
        if (!type.IsItem) GesComputedEmitter.Names(type.Layout.Computed, type.Name, swift: true, names);

        GesSchemaPlanner.Unique(name, names);
        if (!type.IsItem)
        {
            var statics = new List<(string, string)> { ("schemaHash", "the schema hash"), ("bindingHash", "the binding hash"), ("maxByteCount", "the largest encoding"), ("readKey", "the generated member readKey") };
            foreach (var constant in type.Layout.Constants)
            {
                if (Array.IndexOf(StaticReserved, constant.Name) >= 0)
                    throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{name}', the let {constant.Name} takes the name of a member that every TypeScript class has.");
                statics.Add((constant.Name, "the let " + constant.Name));
            }

            GesSchemaPlanner.Unique(name, statics);
        }

        Declare(name, type.IsItem ? type.IsFailure ? $"the failures in '{_owner}'" : $"the elements of a list in '{_owner}'" : $"the {Kind(type)} {Written(type)}");
        var outer = _owner;
        _owner = name;
        code.Line(type.IsItem ? type.IsFailure ? "/** A failure: its reason and what it says about it. */" : "/** An element of the list. */" : $"/** The {Kind(type)} `{Written(type)}`, written and read over the bit primitives. */");
        code.Open($"export class {name} {{");
        if (!type.IsItem)
        {
            Constants(code, type.Layout);
            Paths(code, type);
        }

        foreach (var field in type.Fields) Members(code, field);
        foreach (var (tag, tagName, _) in type.Tags)
        {
            code.Line($"/** Whether the tag `#{tag}` is set. */");
            code.Line($"{Member(tagName)}: boolean = false;");
        }

        if (!type.IsItem && type.Layout.Computed.Length > 0) _computed!.Members(code, type.Name, type.Layout.Computed, "");
        Methods(code, type);
        var deltas = type.Kind == GesSchemaKind.Schema && !type.IsItem;
        Extras(code, type, deltas);
        code.Close();
        foreach (var field in type.Fields) Declarations(code, field.Value);
        _owner = outer;
    }

    // The paths of a type's nodes in node order, which errors name.
    private static void Paths(GesSchemaPlanner.Code code, GesPlanType type)
    {
        code.Line("/** @internal The paths of the nodes, which errors name. */");
        if (type.Paths.Count == 0)
        {
            code.Line("static readonly __paths: readonly string[] = [];");
            return;
        }

        code.Line("static readonly __paths: readonly string[] = [");
        foreach (var path in type.Paths) code.Line("    " + Quote(path) + ",");
        code.Line("];");
    }

    // The members that a type's fields declare, for the collision check.
    private static void FieldNames(GesPlanType type, List<(string, string)> names)
    {
        foreach (var field in type.Fields)
        {
            names.Add((GesSchemaPlanner.Camel(field.Base), "the field " + field.Layout.Name));
            if (field.Value.Encoding.Kind == GesLayoutKind.List && field.Value.Encoding.Poly)
                names.Add((GesSchemaPlanner.Camel(field.Base) + "Poly", "the polygon view of " + field.Layout.Name));
            if (field.Value.Encoding.Kind != GesLayoutKind.Union) continue;
            foreach (var alternative in field.Value.Alternatives)
                if (alternative.Encoding.Kind != GesLayoutKind.Nothing)
                    names.Add((GesSchemaPlanner.Camel(alternative.Base), $"the alternative {alternative.Label} of {field.Layout.Name}"));
        }
    }

    private static void Constants(GesSchemaPlanner.Code code, GesLayoutType layout)
    {
        code.Line("/** The schema hash, independent of parameter values. */");
        code.Line($"static readonly schemaHash: bigint = {Hex64(layout.Hash)};");
        code.Line("/** The hash over the schema hash and the parameter values this code was generated with. */");
        code.Line($"static readonly bindingHash: bigint = {Hex64(layout.BindingHash)};");
        code.Line("/** The size of the largest encoding in bytes. */");
        code.Line($"static readonly maxByteCount: number = {layout.MaxByteCount.ToString(CultureInfo.InvariantCulture)};");
        Lets(code, layout.Constants);
    }

    // The lets of a schema, in base units; a Percentage holds its ratio, and an integer beyond 2^53 is a bigint.
    internal static void Lets(GesSchemaPlanner.Code code, List<GesLayoutConstant> constants)
    {
        foreach (var constant in constants)
        {
            code.Line($"/** `{GesSchemaPlanner.ConstantSource(constant)}` */");
            var value = GesSchemaPlanner.ConstantValue(constant);
            var big = constant.Integer && BigInteger.Abs(BigInteger.Parse(value, CultureInfo.InvariantCulture)) > MaxSafe;
            // A class body admits a static field of this name only as a computed key.
            var name = constant.Name == "constructor" ? "[\"constructor\"]" : constant.Name;
            code.Line($"static readonly {name}: {(big ? "bigint" : "number")} = {value}{(big ? "n" : "")};");
        }
    }

    private void Members(GesSchemaPlanner.Code code, GesPlanField field)
    {
        var value = field.Value;
        var type = TypeName(value);
        var description = Description(value);
        if (field.Optional)
        {
            code.Line($"/** The field `{field.Layout.Name}`{description}; undefined when absent. */");
            code.Line($"{Member(field.Base)}: {type} | undefined = undefined;");
        }
        else
        {
            code.Line($"/** The field `{field.Layout.Name}`{description}. */");
            code.Line($"{Member(field.Base)}: {type} = {Zero(value)};");
        }

        if (value.Encoding.Kind == GesLayoutKind.List && value.Encoding.Poly)
        {
            var points = "this." + Member(field.Base);
            code.Line($"/** The field `{field.Layout.Name}` as a polygon{(field.Optional ? ", undefined when absent" : "")}; reading it allocates. */");
            code.Line(field.Optional
                ? $"get {Member(field.Base + "Poly")}(): GesPoly | undefined {{ return {points} === undefined ? undefined : new GesPoly({points}); }}"
                : $"get {Member(field.Base + "Poly")}(): GesPoly {{ return new GesPoly({points}); }}");
        }

        if (value.Encoding.Kind != GesLayoutKind.Union) return;
        foreach (var alternative in value.Alternatives)
        {
            if (alternative.Encoding.Kind == GesLayoutKind.Nothing) continue;
            code.Line($"/** The value of `{field.Layout.Name}` when its alternative is `{alternative.Label}`{Description(alternative)}. */");
            code.Line($"{Member(alternative.Base)}: {TypeName(alternative)} = {Zero(alternative)};");
        }
    }

    private static string Description(GesPlanValue value)
    {
        var encoding = value.Encoding;
        return encoding.Kind switch
        {
            GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Integer when encoding.Unit != "none" => $", in {encoding.Unit}",
            GesLayoutKind.Point or GesLayoutKind.Vector or GesLayoutKind.Box or GesLayoutKind.Disc when encoding.Unit != "none" => $", in {encoding.Unit}",
            GesLayoutKind.List when encoding.Poly => $", the points of a polygon{(encoding.Unit != "none" ? " in " + encoding.Unit : "")}, at most {encoding.MaxCount.ToString(CultureInfo.InvariantCulture)}",
            GesLayoutKind.Union => ", the selected alternative",
            GesLayoutKind.List => $", {(encoding.Fixed ? "exactly" : "at most")} {encoding.MaxCount.ToString(CultureInfo.InvariantCulture)} elements",
            GesLayoutKind.Text when encoding.TagName => ", a tag name without #",
            _ => ""
        };
    }

    // The name of a nested declaration of the current record: a Tag, Flags or a union's alternatives.
    private string NestedName(GesPlanValue value) => value.Encoding.Kind switch
    {
        GesLayoutKind.Tag => value.TagType.Length > 0 ? value.TagType : _owner + "_" + value.Base + "Tag",
        GesLayoutKind.Flags => _owner + "_" + value.Base + "Flag",
        GesLayoutKind.Union => _owner + "_" + value.Base + "Alternative",
        _ => ""
    };

    // Whether an integer is a bigint: without a range, beyond ±(2^53 − 1), or a handle's id, part or revision.
    private bool IsBig(GesPlanValue value)
    {
        var encoding = value.Encoding;
        if (encoding.Kind != GesLayoutKind.Integer) return false;
        if (_big.Contains(value) || !encoding.Range) return true;
        var lower = new BigInteger(encoding.Lower);
        return lower < -MaxSafe || lower + new BigInteger(encoding.MaxIndex) > MaxSafe;
    }

    // Whether the index of an integer needs a bigint: that of a bigint, or one of a number beyond 2^53 − 1.
    private bool BigIndex(GesPlanValue value) => IsBig(value) || (value.Encoding.Kind == GesLayoutKind.Integer && new BigInteger(value.Encoding.MaxIndex) > MaxSafe);

    private string TypeName(GesPlanValue value) => value.Encoding.Kind switch
    {
        GesLayoutKind.Boolean => "boolean",
        GesLayoutKind.Integer => IsBig(value) ? "bigint" : "number",
        GesLayoutKind.Quantized or GesLayoutKind.Float => "number",
        GesLayoutKind.Schema => value.Item is not null ? _owner + "_" + value.Item.Name : value.Encoding.Schema,
        GesLayoutKind.Text => "string",
        GesLayoutKind.Bytes => "Uint8Array",
        GesLayoutKind.Point => "GesPoint",
        GesLayoutKind.Vector => "GesVector",
        GesLayoutKind.Box => "GesBox",
        GesLayoutKind.Disc => "GesDisc",
        GesLayoutKind.Temporal => GesTemporalPlan.TypeName(value.Encoding.TemporalKind),
        GesLayoutKind.List => ElementName(value) + "[]",
        GesLayoutKind.Handle => value.HandleType,
        GesLayoutKind.Flags => $"Set<{NestedName(value)}>",
        _ => NestedName(value)
    };

    private string ElementName(GesPlanValue list) => list.Item is not null ? _owner + "_" + list.Item.Name : TypeName(list.Element!);

    private string Zero(GesPlanValue value) => value.Encoding.Kind switch
    {
        GesLayoutKind.Boolean => "false",
        GesLayoutKind.Integer => IsBig(value) ? "0n" : "0",
        GesLayoutKind.Quantized or GesLayoutKind.Float => "0",
        GesLayoutKind.Text => "\"\"",
        GesLayoutKind.Bytes => "new Uint8Array(0)",
        GesLayoutKind.Tag => Quote(value.Encoding.Tags[0]),
        GesLayoutKind.Union => Quote(Member(value.Alternatives[0].Label)),
        GesLayoutKind.List => "[]",
        GesLayoutKind.Flags => "new Set()",
        GesLayoutKind.Box => "new GesBox()",
        GesLayoutKind.Disc => "new GesDisc()",
        GesLayoutKind.Handle when value.HandleRoot is not null
            => $"new {value.HandleType}({KeyZero(value.HandleRoot.Model, GesCSharpEmitter.HandleRootType(value))}, {KeyZero(value.Handle!.Model.Part)})",
        GesLayoutKind.Handle => KeyZero(value.Handle!.Model, value.HandleType),
        _ => $"new {TypeName(value)}()"
    };

    // The smallest key of a handle: an empty Text or the minimum, so the placeholder of a new record is a valid handle.
    private static string KeyZero(GesHandleKey key) => key.IsText ? "\"\"" : BigLiteral(key.Minimum);

    // The handle of the smallest id; for an id of several values the empty set, whose canonical text it is, or an empty text.
    private static string KeyZero(GesModelHandle handle, string type) => handle.IdValues is { } ids
        ? $"{type}.__unchecked({(ids.IsSet ? "\"[]\"" : "\"\"")})"
        : $"new {type}({KeyZero(handle.Id)})";

    private void Methods(GesSchemaPlanner.Code code, GesPlanType type)
    {
        if (!type.IsItem)
        {
            PublicMethods(code, type.Name, [$"this.__writeFields(writer, {type.Name}.__paths, 0);"], [$"this.__readFields(reader, {type.Name}.__paths, 0);"], "record");
            var key = type.Fields.Count > 0 && type.Fields[0].Key ? type.Fields[0] : null;
            if (key is not null)
            {
                code.Blank();
                code.Line("/**");
                code.Line(" * Reads the key, which comes first, before a caller chooses a baseline.");
                code.Line(" * @throws {@link GesWireError} when the data ends before the key does or holds an invalid key.");
                code.Line(" */");
                Function(code, $"static readKey", "data: Uint8Array", ": " + TypeName(key.Value), inner =>
                {
                    inner.Line("const reader = new GesBitReader(data);");
                    inner.Line($"const paths = {type.Name}.__paths;");
                    inner.Line("const at = 0;");
                    inner.Line($"let key: {TypeName(key.Value)} = {Zero(key.Value)};");
                    Read(inner, key.Value, "key");
                    inner.Line("return key;");
                });
            }
        }

        FieldMethods(code, type);
    }

    // Writes and reads a type's fields in wire order, at the paths that start at `at`.
    private void FieldMethods(GesSchemaPlanner.Code code, GesPlanType type)
    {
        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__writeFields", "writer: GesBitWriter, paths: readonly string[], at: number" + LevelParameter(type), ": void", inner =>
        {
            foreach (var field in type.Fields)
            {
                var target = "this." + Member(field.Base);
                if (!field.Optional)
                {
                    Write(inner, field.Value, target);
                    continue;
                }

                var local = "value" + N(field.Value.Node);
                inner.Line($"const {local} = {target};");
                inner.Open($"if ({local} !== undefined) {{");
                inner.Line("writer.write(1, 1);");
                Write(inner, field.Value, local);
                inner.Close("} else {");
                inner.Line("    writer.write(0, 1);");
                inner.Line("}");
            }

            foreach (var (_, name, _) in type.Tags) inner.Line($"writer.write(this.{Member(name)} ? 1 : 0, 1);");
        });
        code.Blank();
        code.Line("/** @internal */");
        Function(code, "__readFields", "reader: GesBitReader, paths: readonly string[], at: number" + LevelParameter(type), ": void", inner =>
        {
            foreach (var field in type.Fields)
            {
                var target = "this." + Member(field.Base);
                if (!field.Optional)
                {
                    Read(inner, field.Value, target);
                    continue;
                }

                var local = "value" + N(field.Value.Node);
                inner.Open($"if (reader.read(1, {Path(field.Value)}) !== 0) {{");
                inner.Line($"let {local}: {TypeName(field.Value)} = {target} ?? {Zero(field.Value)};");
                Read(inner, field.Value, local);
                inner.Line($"{target} = {local};");
                inner.Close("} else {");
                inner.Line($"    {target} = undefined;");
                inner.Line("}");
            }

            foreach (var (_, name, node) in type.Tags) inner.Line($"this.{Member(name)} = reader.read(1, paths[at + {N(node)}]!) !== 0;");
        });
    }

    private static void PublicMethods(GesSchemaPlanner.Code code, string type, List<string> write, List<string> read, string what)
    {
        code.Blank();
        code.Line("/**");
        code.Line($" * Writes this {what} into a buffer; `maxByteCount` bytes always suffice.");
        code.Line(" * @returns The number of bytes written.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field or the buffer is too small.");
        code.Line(" */");
        code.Open("write(buffer: Uint8Array): number {");
        code.Line("const writer = new GesBitWriter(buffer);");
        foreach (var line in write) code.Line(line);
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Counts the bytes that `write` writes for this {what}, without writing them.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
        code.Line(" */");
        code.Open("encodedByteCount(): number {");
        code.Line("const writer = GesBitWriter.counting();");
        foreach (var line in write) code.Line(line);
        code.Line("return writer.finish();");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Writes this {what} into a new array of its exact size.");
        code.Line(" * @throws {@link GesWireError} when a value does not fit its field.");
        code.Line(" */");
        code.Open("encoded(): Uint8Array {");
        code.Line("const buffer = new Uint8Array(this.encodedByteCount());");
        code.Line("this.write(buffer);");
        code.Line("return buffer;");
        code.Close();
        code.Blank();
        code.Line("/**");
        code.Line($" * Reads a {what} from untrusted data into this instance. After an error its values are unspecified.");
        code.Line(" * @param data - The data; it may continue after the record.");
        code.Line(" * @param byteLimit - An optional limit on the bytes of this record.");
        code.Line(" * @returns The number of bytes the record occupies.");
        code.Line($" * @throws {{@link GesWireError}} when the data is no valid {what}.");
        code.Line(" */");
        code.Open("read(data: Uint8Array, byteLimit: number = Number.MAX_SAFE_INTEGER): number {");
        code.Line("const reader = new GesBitReader(data, byteLimit);");
        foreach (var line in read) code.Line(line);
        code.Line("return reader.finish();");
        code.Close();
        _ = type;
    }

    // A message set: its parameters, the selected member and one record per member, with the member as a case.
    private void MessageSet(GesSchemaPlanner.Code code, GesPlanType type)
    {
        var name = type.Name;
        var names = new List<(string, string)> { ("selected", "the selected member"), ("asCase", "the generated member asCase"), ("assign", "the generated member assign") };
        foreach (var reserved in Reserved) names.Add((reserved, "the generated member " + reserved));
        foreach (var member in type.MemberNames) names.Add((GesSchemaPlanner.Camel(member), "the member " + member));
        FieldNames(type, names);
        GesSchemaPlanner.Unique(name, names);
        Declare(name, $"the message set {type.Layout.Declared}");
        var memberType = name + "_Member";
        var caseType = name + "_Case";
        var outer = _owner;
        _owner = name;
        var width = type.Layout.MemberWidth.ToString(CultureInfo.InvariantCulture);
        var parameters = type.Fields.Count > 0;
        code.Line($"/** The message set `{type.Layout.Declared}`: {(parameters ? "its parameters and " : "")}one of its messages. */");
        code.Open($"export class {name} {{");
        Constants(code, type.Layout);
        if (parameters)
        {
            Paths(code, type);
            foreach (var field in type.Fields) Members(code, field);
        }

        code.Line("/** The message this record holds. */");
        code.Line($"selected: {memberType} = {Quote(Member(type.MemberNames[0]))};");
        foreach (var (member, record) in type.MemberPairs)
        {
            code.Line($"/** The message when `selected` is `{Member(member)}`. */");
            code.Line($"{Member(member)}: {record} = new {record}();");
        }

        var write = new List<string>();
        var read = new List<string>();
        if (parameters)
        {
            write.Add($"this.__writeFields(writer, {name}.__paths, 0);");
            read.Add($"this.__readFields(reader, {name}.__paths, 0);");
        }

        write.Add("switch (this.selected) {");
        read.Add($"const index = reader.read({width}, \"\");");
        if ((ulong)type.Members.Count - 1 < Full(type.Layout.MemberWidth)) read.Add($"if (index > {N(type.Members.Count - 1)}) throw new GesWireError(GesWireError.invalidIndex, \"\");");
        read.Add($"this.selected = ([{string.Join(", ", type.MemberNames.ConvertAll(member => Quote(Member(member))))}] as const)[index]!;");
        read.Add("switch (this.selected) {");
        var position = 0;
        foreach (var (member, record) in type.MemberPairs)
        {
            write.AddRange([$"    case {Quote(Member(member))}:", $"        writer.write({N(position)}, {width});", $"        this.{Member(member)}.__writeFields(writer, {record}.__paths, 0);", "        break;"]);
            read.AddRange([$"    case {Quote(Member(member))}:", $"        this.{Member(member)}.__readFields(reader, {record}.__paths, 0);", "        break;"]);
            position++;
        }

        write.AddRange(["    default:", "        throw new GesWireError(GesWireError.unknownTag, \"\");", "}"]);
        read.Add("}");
        PublicMethods(code, name, write, read, "message");
        if (parameters) FieldMethods(code, type);
        code.Blank();
        code.Line("/** The selected message as a case. */");
        code.Open($"get asCase(): {caseType} {{");
        code.Line("switch (this.selected) {");
        for (var index = 0; index < type.MemberNames.Count; index++)
        {
            var member = Member(type.MemberNames[index]);
            code.Line(index + 1 < type.MemberNames.Count ? $"    case {Quote(member)}:" : "    default:");
            code.Line($"        return {{ member: {Quote(member)}, value: this.{member} }};");
        }

        code.Line("}");
        code.Close();
        code.Blank();
        code.Line("/** Selects the message of a case and stores its record. */");
        code.Open($"assign(value: {caseType}): void {{");
        code.Line("switch (value.member) {");
        foreach (var member in type.MemberNames)
        {
            code.Line($"    case {Quote(Member(member))}:");
            code.Line($"        this.selected = {Quote(Member(member))};");
            code.Line($"        this.{Member(member)} = value.value;");
            code.Line("        break;");
        }

        code.Line("}");
        code.Close();
        code.Blank();
        code.Line("/** Copies the parameters and the selected message of another record into this one. */");
        code.Open($"copyFrom(other: {name}): void {{");
        code.Line("if (this === other) return;");
        foreach (var field in type.Fields) CopyField(code, field, "other");
        code.Line("this.selected = other.selected;");
        foreach (var member in type.MemberNames) code.Line($"this.{Member(member)}.copyFrom(other.{Member(member)});");
        code.Close();
        code.Close();
        code.Blank();
        code.Line($"/** The messages of the set `{type.Layout.Declared}`, in declared order. */");
        Declare(memberType, $"the members of the message set {type.Layout.Declared}");
        code.Line($"export type {memberType} = {string.Join(" | ", type.MemberNames.ConvertAll(member => Quote(Member(member))))};");
        code.Blank();
        code.Line($"/** A message of the set `{type.Layout.Declared}` as a value: its member and its record. */");
        Declare(caseType, $"the cases of the message set {type.Layout.Declared}");
        code.Line($"export type {caseType} =");
        var pairs = new List<(string Member, string Record)>(type.MemberPairs);
        for (var index = 0; index < pairs.Count; index++)
            code.Line($"    | {{ readonly member: {Quote(Member(pairs[index].Member))}; readonly value: {pairs[index].Record} }}{(index + 1 == pairs.Count ? ";" : "")}");
        foreach (var field in type.Fields) Declarations(code, field.Value);
        _owner = outer;
    }

    private static string Path(GesPlanValue value) => $"paths[at + {N(value.Node)}]!";

    // A recursive schema's methods take the level of the record, 1 where a caller enters the recursion.
    private static string LevelParameter(GesPlanType type) => type.Depth > 0 ? ", level: number = 1" : "";

    // The level argument of a call into a record: one deeper for the element of a recursive List.
    private static string NextLevel(GesPlanValue value) => value.Recursive ? ", level + 1" : "";

    // The level that the item of a recursive union takes: that of the record holding the List.
    private static string ItemLevel(GesPlanValue element) => element.PassesLevel ? ", level" : "";

    private static string Throw(string code, GesPlanValue value) => $"throw new GesWireError(GesWireError.{code}, {Path(value)});";

    // Opens the levels of a recursive List that hold elements; at its depth the List holds nothing, so data there is deeper.
    private static void OpenLevels(GesSchemaPlanner.Code code, GesPlanValue value, string count)
    {
        var depth = N(value.Depth);
        code.Open($"if (level >= {depth}) {{");
        code.Line($"if ({count} > 0) throw new GesWireError(GesWireError.tooDeep, {Path(value)}, \"deeper than depth {depth}\");");
        code.Close("} else {");
        code.Indent();
    }

    private void Write(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var encoding = value.Encoding;
        var width = N(encoding.Width);
        var max = encoding.MaxCount.ToString(CultureInfo.InvariantCulture);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Boolean:
                code.Line($"writer.write({target} ? 1 : 0, 1);");
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags:
                code.Line(WriteWire(value, WireExpression(code, value, target)));
                break;
            case GesLayoutKind.Text when encoding.TagName:
                code.Line($"GesWireRules.writeTagName(writer, {target}, {width}, {max}, {Path(value)});");
                break;
            case GesLayoutKind.Text:
                code.Line($"GesWireRules.writeText(writer, {target}, {width}, {max}, {Path(value)});");
                break;
            case GesLayoutKind.Bytes:
                code.Line($"GesWireRules.writeBytes(writer, {target}, {width}, {max}, {Path(value)});");
                break;
            case GesLayoutKind.List:
                var node = N(value.Node);
                if (value.Depth > 0) OpenLevels(code, value, target + ".length");
                code.Line($"if ({target}.length > {max}) {Throw("tooLong", value)}");
                if (value.HandleMap)
                {
                    code.Open($"for (let position{node} = 1; position{node} < {target}.length; position{node}++) {{");
                    code.Line($"if ({HandleCompare(value, $"{target}[position{node} - 1]!", $"{target}[position{node}]!")} >= 0) throw new GesWireError(GesWireError.invalidKeyOrder, {HandleKeyPath(value)});");
                    code.Close();
                }

                if (encoding.Fixed) code.Line($"if ({target}.length < {max}) {Throw("tooShort", value)}");
                else code.Line($"writer.write({target}.length, {width});");
                code.Open($"for (const item{node} of {target}) {{");
                if (value.Item is not null) code.Line($"item{node}.__writeFields(writer, paths, at + {N(value.Element!.Node)}{ItemLevel(value.Element)});");
                else Write(code, value.Element!, "item" + node);
                code.Close();
                if (value.Depth > 0) code.Close();
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                foreach (var axis in value.Axes) Write(code, axis, target + "." + Member(axis.Base));
                foreach (var axis in GesSchemaPlanner.Omitted(value)) code.Line($"if ({target}.{Member(axis)} !== 0) {Throw("typeMismatch", value)}");
                break;
            case GesLayoutKind.Box:
                foreach (var corner in value.Corners) Write(code, corner, target + "." + Member(corner.Base));
                break;
            case GesLayoutKind.Disc:
                foreach (var part in value.Corners) Write(code, part, target + "." + Member(part.Base));
                if (value.Corners.Count == 1) code.Line($"if ({target}.radius !== 0) {Throw("typeMismatch", value)}");
                break;
            case GesLayoutKind.Temporal when GesTemporalPlan.IsDuration(value):
                // The parts the form excludes are zero, and each held part is an integer with its range.
                foreach (var excluded in GesTemporalPlan.Excluded(value)) code.Line($"if ({target}.{Member(excluded)} !== 0) {Throw("outOfRange", value)}");
                foreach (var part in value.Corners) Write(code, part, target + "." + Member(part.Base));
                break;
            case GesLayoutKind.Temporal:
                Write(code, GesTemporalPlan.Count(value), target + "." + GesTemporalPlan.CountMember(encoding.TemporalKind, true));
                break;
            case GesLayoutKind.Schema:
                code.Line($"{target}.__writeFields(writer, paths, at + {N(value.Node + 1)}{NextLevel(value)});");
                break;
            case GesLayoutKind.Handle:
                WriteHandle(code, value, target);
                break;
            case GesLayoutKind.Union:
                code.Line($"switch ({target}) {{");
                for (var index = 0; index < value.Alternatives.Count; index++)
                {
                    var alternative = value.Alternatives[index];
                    code.Open($"case {Quote(Member(alternative.Label))}:");
                    code.Line($"writer.write({N(index)}, {width});");
                    if (alternative.Encoding.Kind != GesLayoutKind.Nothing) Write(code, alternative, "this." + Member(alternative.Base));
                    code.Line("break;");
                    code.Dedent();
                }

                code.Open("default:");
                code.Line(Throw("unknownTag", value));
                code.Close("}");
                break;
        }
    }

    // Writes the wire value of a scalar: a binary64 as its two 32-bit halves, without a bigint.
    private static string WriteWire(GesPlanValue value, string wire) =>
        value.Encoding.Kind == GesLayoutKind.Float ? $"writer.writeBinary64({wire});" : $"writer.write({wire}, {N(value.Encoding.Width)});";

    // The wire value of a scalar: its index, the binary64 with negative zero made zero, or its mask, after the checks that
    // writing it needs. Locals carry the node.
    private string WireExpression(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var encoding = value.Encoding;
        var node = N(value.Node);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Integer when IsBig(value) && !encoding.Range:
                code.Line($"if (BigInt.asIntN(64, {target}) !== {target}) {Throw("outOfRange", value)}");
                return $"BigInt.asUintN(64, {target})";
            case GesLayoutKind.Integer when IsBig(value):
            {
                var lower = BigLiteral(encoding.Lower);
                var period = BigLiteral(new BigInteger(encoding.MaxIndex) + 1);
                if (encoding.Wrapping) return $"((({target} - {lower}) % {period}) + {period}) % {period}";
                code.Line($"if ({target} < {lower} || {target} > {BigLiteral(new BigInteger(encoding.Lower) + new BigInteger(encoding.MaxIndex))}) {Throw("outOfRange", value)}");
                return $"{target} - {lower}";
            }
            case GesLayoutKind.Integer:
            {
                code.Line($"if (!Number.isInteger({target})) {Throw("notRepresentable", value)}");
                if (BigIndex(value))
                {
                    var lower = BigLiteral(encoding.Lower);
                    var period = BigLiteral(new BigInteger(encoding.MaxIndex) + 1);
                    if (encoding.Wrapping) return $"(((BigInt({target}) - {lower}) % {period}) + {period}) % {period}";
                    code.Line($"if ({target} < {Long(encoding.Lower)} || {target} > {Upper(encoding)}) {Throw("outOfRange", value)}");
                    return $"BigInt({target}) - {lower}";
                }

                if (encoding.Wrapping) return $"GesWireRules.wrappedIndex({target}, {Long(encoding.Lower)}, {Unsigned(encoding.MaxIndex + 1)})";
                code.Line($"if ({target} < {Long(encoding.Lower)} || {target} > {Upper(encoding)}) {Throw("outOfRange", value)}");
                return encoding.Lower == 0 ? target : $"{target} - {Signed(encoding.Lower)}";
            }
            case GesLayoutKind.Quantized when encoding.Wrapping:
                return $"GesWireRules.wrappedQuantizedIndex({target}, {Number(encoding.TenPower)}, {Number(encoding.Numerator)}, {Long(encoding.Lower)}, {Unsigned(encoding.MaxIndex + 1)}, {Path(value)})";
            case GesLayoutKind.Quantized:
                return $"GesWireRules.quantizedIndex({target}, {Num(encoding.LowerValue)}, {Num(encoding.UpperValue)}, {Number(encoding.TenPower)}, {Number(encoding.Numerator)}, {Long(encoding.Lower)}, {Path(value)})";
            case GesLayoutKind.Float:
                code.Line($"if (Number.isNaN({target})) {Throw("notRepresentable", value)}");
                if (encoding.Range) code.Line($"if ({target} < {Num(encoding.LowerValue)} || {target} > {Num(encoding.UpperValue)}) {Throw("outOfRange", value)}");
                return $"{target} === 0 ? 0 : {target}";
            case GesLayoutKind.Tag:
                code.Line($"const tag{node} = {TagsArray(value)}.indexOf({target});");
                code.Line($"if (tag{node} < 0) {Throw("unknownTag", value)}");
                return "tag" + node;
            default:
            {
                // Flags: one bit per member in declared order, in a bigint beyond 31 members.
                var big = encoding.Width > 31;
                code.Line($"let mask{node} = {(big ? "0n" : "0")};");
                code.Open($"for (const flag{node} of {target}) {{");
                code.Line($"const bit{node} = {TagsArray(value)}.indexOf(flag{node});");
                code.Line($"if (bit{node} < 0) {Throw("unknownTag", value)}");
                code.Line(big ? $"mask{node} |= 1n << BigInt(bit{node});" : $"mask{node} |= 1 << bit{node};");
                code.Close();
                return "mask" + node;
            }
        }
    }

    private void Read(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var encoding = value.Encoding;
        var width = N(encoding.Width);
        var max = encoding.MaxCount.ToString(CultureInfo.InvariantCulture);
        var node = N(value.Node);
        switch (encoding.Kind)
        {
            case GesLayoutKind.Boolean:
                code.Line($"{target} = reader.read(1, {Path(value)}) !== 0;");
                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float or GesLayoutKind.Tag or GesLayoutKind.Flags:
                code.Line($"{target} = {ValueExpression(value, ReadWire(code, value))};");
                break;
            case GesLayoutKind.Text when encoding.TagName:
                code.Line($"{target} = GesWireRules.readTagName(reader, {width}, {max}, {Held(target)}, {Path(value)});");
                break;
            case GesLayoutKind.Text:
                code.Line($"{target} = GesWireRules.readText(reader, {width}, {max}, {Held(target)}, {Path(value)});");
                break;
            case GesLayoutKind.Bytes:
                code.Line($"{target} = GesWireRules.readBytes(reader, {width}, {max}, {Path(value)});");
                break;
            case GesLayoutKind.List:
            {
                var element = value.Element!;
                var name = ElementName(value);
                var list = "list" + node;
                code.Line($"const {list}: {name}[] = [];");
                if (value.Depth > 0)
                {
                    // The deepest level reads no count, since its List takes no bits.
                    code.Open($"if (level < {N(value.Depth)}) {{");
                }
                else code.Open("{");
                if (encoding.Fixed) code.Line($"const count{node} = {max};");
                else
                {
                    code.Line($"const count{node} = reader.read({width}, {Path(value)});");
                    code.Line($"if (count{node} > {max}) {Throw("invalidCount", value)}");
                }

                code.Open($"for (let index{node} = 0; index{node} < count{node}; index{node}++) {{");
                if (value.Item is not null)
                {
                    code.Line($"const item{node} = new {name}();");
                    code.Line($"item{node}.__readFields(reader, paths, at + {N(element.Node)}{ItemLevel(element)});");
                }
                else if (element.Encoding.Kind == GesLayoutKind.Schema)
                {
                    code.Line($"const item{node} = new {name}();");
                    Read(code, element, "item" + node);
                }
                else
                {
                    code.Line($"let item{node}: {name};");
                    Read(code, element, "item" + node);
                }

                if (value.HandleMap)
                {
                    code.Line($"const previous{node} = {list}[{list}.length - 1];");
                    code.Line($"if (previous{node} !== undefined && {HandleCompare(value, "previous" + node, "item" + node)} >= 0) throw new GesWireError(GesWireError.invalidKeyOrder, {HandleKeyPath(value)});");
                }

                code.Line($"{list}.push(item{node});");
                code.Close();
                code.Close();
                code.Line($"{target} = {list};");
                break;
            }
            case GesLayoutKind.Point or GesLayoutKind.Vector:
            {
                // The axes arrive one by one into locals; the value is immutable.
                var axes = new List<string>();
                foreach (var axis in new[] { "X", "Y", "Z" })
                {
                    var plan = value.Axes.Find(candidate => candidate.Base == axis);
                    if (plan is null)
                    {
                        axes.Add("0");
                        continue;
                    }

                    var local = Member(axis) + N(plan.Node);
                    code.Line($"let {local}: number;");
                    Read(code, plan, local);
                    axes.Add(local);
                }

                while (axes.Count > 0 && axes[axes.Count - 1] == "0") axes.RemoveAt(axes.Count - 1);
                code.Line($"{target} = new {(encoding.Kind == GesLayoutKind.Point ? "GesPoint" : "GesVector")}({string.Join(", ", axes)});");
                break;
            }
            case GesLayoutKind.Box:
                // The corners arrive as two Points; the box orders them.
                foreach (var corner in value.Corners)
                {
                    code.Line($"let {corner.Label}{node}: GesPoint;");
                    Read(code, corner, corner.Label + node);
                }

                code.Line($"{target} = new GesBox(lower{node}, upper{node});");
                break;
            case GesLayoutKind.Disc:
                // The centre and the radius, which a block can leave out; the disc takes the radius's magnitude.
                var hasCenter = value.Corners.Exists(part => part.Label == "center");
                var hasRadius = value.Corners.Exists(part => part.Label == "radius");
                foreach (var part in value.Corners)
                {
                    code.Line($"let {part.Label}{node}: {(part.Label == "center" ? "GesPoint" : "number")};");
                    Read(code, part, part.Label + node);
                }

                code.Line($"{target} = new GesDisc({(hasCenter ? "center" + node : "new GesPoint()")}, {(hasRadius ? "radius" + node : "0")});");
                break;
            case GesLayoutKind.Temporal when GesTemporalPlan.IsDuration(value):
                // The parts in wire order; nonzero parts of different signs are no Duration.
                foreach (var part in value.Corners)
                {
                    code.Line($"let {part.Label}{node}: number;");
                    Read(code, part, part.Label + node);
                }

                if (GesTemporalPlan.MixedSigns(value, node) is { } mixed) code.Line($"if ({mixed}) {Throw("outOfRange", value)}");
                code.Line($"{target} = new GesDuration({GesTemporalPlan.Parts(value, node)});");
                break;
            case GesLayoutKind.Temporal:
                code.Line($"let count{node}: number;");
                Read(code, GesTemporalPlan.Count(value), "count" + node);
                code.Line($"{target} = {GesTemporalPlan.TypeScriptValue(encoding.TemporalKind, "count" + node)};");
                break;
            case GesLayoutKind.Schema:
                code.Line($"{target}.__readFields(reader, paths, at + {N(value.Node + 1)}{NextLevel(value)});");
                break;
            case GesLayoutKind.Handle:
                ReadHandle(code, value, target);
                break;
            case GesLayoutKind.Union:
            {
                code.Line($"const choice{node} = reader.read({width}, {Path(value)});");
                if ((ulong)value.Alternatives.Count - 1 < Full(encoding.Width)) code.Line($"if (choice{node} > {N(value.Alternatives.Count - 1)}) {Throw("invalidIndex", value)}");
                code.Line($"{target} = ([{string.Join(", ", value.Alternatives.ConvertAll(alternative => Quote(Member(alternative.Label))))}] as const)[choice{node}]!;");
                var reads = value.Alternatives.FindAll(alternative => alternative.Encoding.Kind != GesLayoutKind.Nothing);
                if (reads.Count == 0) break;
                code.Line($"switch (choice{node}) {{");
                for (var index = 0; index < value.Alternatives.Count; index++)
                {
                    var alternative = value.Alternatives[index];
                    if (alternative.Encoding.Kind == GesLayoutKind.Nothing) continue;
                    code.Open($"case {N(index)}: {{");
                    Read(code, alternative, "this." + Member(alternative.Base));
                    code.Line("break;");
                    code.Close();
                }

                code.Line("}");
                break;
            }
        }
    }

    // Reads the wire value of a scalar into a local and checks it; returns the local.
    private string ReadWire(GesSchemaPlanner.Code code, GesPlanValue value)
    {
        var encoding = value.Encoding;
        var node = N(value.Node);
        var local = "wire" + node;
        var width = N(encoding.Width);
        if (encoding.Kind == GesLayoutKind.Float)
        {
            // Without NaN and negative zero, two binary64 wire values are equal exactly when their bits are.
            code.Line($"const {local} = reader.readBinary64({Path(value)});");
            code.Line($"if ({(encoding.Range ? "!Number.isFinite" : "Number.isNaN")}({local}) || Object.is({local}, -0)) {Throw("invalidNumber", value)}");
            if (encoding.Range) code.Line($"if ({local} < {Num(encoding.LowerValue)} || {local} > {Num(encoding.UpperValue)}) {Throw("outOfRange", value)}");
            return local;
        }

        var big = WireIsBig(value);
        code.Line($"const {local} = reader.{(big ? "readBig" : "read")}({width}, {Path(value)});");
        var largest = encoding.Kind switch
        {
            GesLayoutKind.Tag => (ulong)encoding.Tags.Count - 1,
            GesLayoutKind.Flags => Full(encoding.Width),
            _ => encoding.MaxIndex
        };
        if (largest < Full(encoding.Width)) code.Line($"if ({local} > {(big ? Unsigned(largest) + "n" : Unsigned(largest))}) {Throw("invalidIndex", value)}");
        return local;
    }

    // Whether the wire value of a scalar is a bigint: an index beyond 2^53 − 1 or a wide mask. A binary64 is a number.
    private bool WireIsBig(GesPlanValue value) => value.Encoding.Kind switch
    {
        GesLayoutKind.Integer => BigIndex(value),
        GesLayoutKind.Flags => value.Encoding.Width > 31,
        _ => false
    };

    // The value of a checked wire value.
    private string ValueExpression(GesPlanValue value, string wire)
    {
        var encoding = value.Encoding;
        switch (encoding.Kind)
        {
            case GesLayoutKind.Integer when IsBig(value) && !encoding.Range:
                return $"BigInt.asIntN(64, {wire})";
            case GesLayoutKind.Integer when IsBig(value):
                return encoding.Lower == 0 ? wire : $"{BigLiteral(encoding.Lower)} + {wire}";
            case GesLayoutKind.Integer when BigIndex(value):
                return $"Number({BigLiteral(encoding.Lower)} + {wire})";
            case GesLayoutKind.Integer:
                return encoding.Lower == 0 ? wire : $"{Long(encoding.Lower)} + {wire}";
            case GesLayoutKind.Quantized:
                return $"GesWireRules.quantizedValue({wire}, {Long(encoding.Lower)}, {Number(encoding.Numerator)}, {Number(encoding.TenPower)})";
            case GesLayoutKind.Float:
                return wire;
            case GesLayoutKind.Tag:
                return $"{TagsArray(value)}[{wire}]!";
            default:
            {
                var node = N(value.Node);
                var count = N(value.Encoding.Tags.Count);
                var test = encoding.Width > 31 ? $"(({wire} >> BigInt(bit)) & 1n) === 1n" : $"(({wire} >>> bit) & 1) === 1";
                return $"new Set({TagsArray(value)}.filter((_, bit) => bit < {count} && {test}))".Replace("bit", "bit" + node);
            }
        }
    }

    // The array of a tag type's or a flag type's members in declared order, whose position is the wire index.
    private string TagsArray(GesPlanValue value) => "__" + NestedName(value);

    // The key member of a handle map's items and the path of the key, where a key out of order is reported.
    private static string HandleKeyPath(GesPlanValue map) => $"paths[at + {N(map.Element!.Node + 1)}]!";

    private static string HandleCompare(GesPlanValue map, string left, string right)
    {
        var key = Member(map.Item!.Fields[0].Base);
        return $"{map.Item.Fields[0].Value.HandleType}.compare({left}.{key}, {right}.{key})";
    }

    // The plan values of a handle's id, version and part; integers among them are bigints.
    private (GesPlanValue Id, GesPlanValue? Version, GesPlanValue? Part) HandleParts(GesPlanValue value)
    {
        var parts = GesCSharpEmitter.HandleParts(value);
        _big.Add(parts.Id);
        if (parts.Version is not null) _big.Add(parts.Version);
        if (parts.Part is not null) _big.Add(parts.Part);
        return parts;
    }

    // Writes a handle's id, version and part; a field without a version leaves the handle's out.
    private void WriteHandle(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var (id, version, part) = HandleParts(value);
        var node = N(value.Node);
        WriteHandleKey(code, id, target + GesCSharpEmitter.IdMember(value, true));
        if (version is not null)
        {
            code.Line($"const version{node} = {target}.version;");
            code.Line($"if (version{node} === undefined) {Throw("missingVersion", version)}");
            if (version.Encoding.Kind == GesLayoutKind.Bytes) code.Line($"writer.writeBytes(version{node});");
            else Write(code, version, "version" + node);
        }

        if (part is not null) WriteHandleKey(code, part, target + ".part");
    }

    private void WriteHandleKey(GesSchemaPlanner.Code code, GesPlanValue key, string target)
    {
        if (key.Encoding.Kind != GesLayoutKind.Text) Write(code, key, target);
        else code.Line($"GesWireRules.writeText(writer, {target}, {N(key.Encoding.Width)}, {key.Encoding.MaxCount.ToString(CultureInfo.InvariantCulture)}, {Path(key)});");
    }

    // The text a read may keep when the bytes say the same; a List's elements start without one.
    private static string Held(string target, string member = "") => target.StartsWith("item", StringComparison.Ordinal) ? "undefined" : target + member;

    // Reads a handle into locals and builds it; a text id that equals the held one keeps its string.
    private void ReadHandle(GesSchemaPlanner.Code code, GesPlanValue value, string target)
    {
        var (id, version, part) = HandleParts(value);
        var node = N(value.Node);
        ReadHandleKey(code, id, "id" + node, Held(target, GesCSharpEmitter.IdMember(value, true)));
        if (GesCSharpEmitter.HoldsIdValues(value)) code.Line($"if (!{GesCSharpEmitter.IdType(value)}.isIdText(id{node})) {Throw("invalidText", id)}");
        if (version is not null)
        {
            if (version.Encoding.Kind == GesLayoutKind.Bytes)
            {
                code.Line($"const version{node} = new Uint8Array({version.Encoding.MaxCount.ToString(CultureInfo.InvariantCulture)});");
                code.Line($"reader.readBytes(version{node}, {Path(version)});");
            }
            else
            {
                code.Line($"let version{node}: bigint;");
                Read(code, version, "version" + node);
            }
        }

        if (part is not null) ReadHandleKey(code, part, "part" + node, Held(target, ".part"));
        code.Line($"{target} = {HandleConstruction(value, version is not null, node)};");
    }

    private void ReadHandleKey(GesSchemaPlanner.Code code, GesPlanValue key, string local, string current)
    {
        if (key.Encoding.Kind == GesLayoutKind.Text)
        {
            code.Line($"const {local} = GesWireRules.readText(reader, {N(key.Encoding.Width)}, {key.Encoding.MaxCount.ToString(CultureInfo.InvariantCulture)}, {current}, {Path(key)});");
            return;
        }

        code.Line($"let {local}: bigint;");
        Read(code, key, local);
    }

    // Builds a handle from the locals of its id, version and part, as C# HandleConstruction.
    private static string HandleConstruction(GesPlanValue value, bool versioned, string node)
    {
        var keyed = value.Handle!.Keyed && versioned;
        var version = versioned ? $", version{node}" : "";
        var rootVersion = keyed ? "" : version;
        // A checked id of several values builds without being checked again.
        if (GesCSharpEmitter.HoldsIdValues(value))
            return value.HandleRoot is not null
                ? $"new {value.HandleType}({GesCSharpEmitter.HandleRootType(value)}.__unchecked(id{node}{rootVersion}), part{node}{(keyed ? version : "")})"
                : $"{value.HandleType}.__unchecked(id{node}{version})";
        return value.HandleRoot is not null
            ? $"new {value.HandleType}(new {GesCSharpEmitter.HandleRootType(value)}(id{node}{rootVersion}), part{node}{(keyed ? version : "")})"
            : $"new {value.HandleType}(id{node}{version})";
    }

    // The nested declarations of a value: tag types, flag types, union alternatives and list items, at file level.
    private void Declarations(GesSchemaPlanner.Code code, GesPlanValue value)
    {
        var name = NestedName(value);
        switch (value.Encoding.Kind)
        {
            case GesLayoutKind.Tag:
                if (value.TagType.Length > 0) break;
                code.Blank();
                TagSet(code, name, value.Encoding.Tags, $"the tags of {_owner}.{Member(value.Base)}", $"The tags of `{_owner}.{Member(value.Base)}`");
                break;
            case GesLayoutKind.Flags:
                code.Blank();
                TagSet(code, name, value.Encoding.Tags, $"the flags of {_owner}.{Member(value.Base)}", $"The members of the flags `{_owner}.{Member(value.Base)}`");
                break;
            case GesLayoutKind.Union:
                code.Blank();
                Declare(name, $"the alternatives of {_owner}.{Member(value.Base)}");
                code.Line($"/** The alternatives of `{_owner}.{Member(value.Base)}`, in declared order. */");
                code.Line($"export type {name} = {string.Join(" | ", value.Alternatives.ConvertAll(alternative => Quote(Member(alternative.Label))))};");
                foreach (var alternative in value.Alternatives) Declarations(code, alternative);
                break;
            case GesLayoutKind.List:
                if (value.Item is not null)
                {
                    code.Blank();
                    Record(code, value.Item, _owner + "_" + value.Item.Name);
                }
                else Declarations(code, value.Element!);
                break;
            case GesLayoutKind.Schema:
                if (value.Item is null) break;
                code.Blank();
                Record(code, value.Item, _owner + "_" + value.Item.Name);
                break;
        }
    }

    // A tag set as a union of string literals, a constant object of its members and the array of their wire order.
    private void TagSet(GesSchemaPlanner.Code code, string name, List<string> tags, string origin, string summary)
    {
        Declare(name, origin);
        Declare("__" + name, "the wire order of " + origin);
        code.Line($"/** {summary}, as their names without `#`. */");
        code.Line($"export type {name} = {string.Join(" | ", tags.ConvertAll(Quote))};");
        code.Blank();
        code.Line($"/** {summary} by name. */");
        code.Line($"export const {name} = {{ {string.Join(", ", tags.ConvertAll(tag => (Identifier(tag) ? tag : Quote(tag)) + ": " + Quote(tag)))} }} as const;");
        code.Blank();
        code.Line($"/** @internal {summary} in declared order, whose position is the wire index. */");
        code.Line($"export const __{name}: readonly {name}[] = [{string.Join(", ", tags.ConvertAll(Quote))}];");
    }

    private static bool Identifier(string text) => Regex.IsMatch(text, "^[A-Za-z_$][A-Za-z0-9_$]*$");

    // Whether code reads a name, rather than holding it in a string literal, such as a tag, or as a member.
    internal static bool Reads(string code, string name) => Regex.IsMatch(Regex.Replace(code, @"""(?:[^""\\\n]|\\.)*""", ""), $@"(?<![\w$.]){Regex.Escape(name)}(?![\w$])");

    // Writes a function or method whose parameters that the body does not use start with `_`, as strict compilers require.
    internal static void Function(GesSchemaPlanner.Code code, string head, string parameters, string result, Action<GesSchemaPlanner.Code> body)
    {
        var inner = new GesSchemaPlanner.Code(code.Depth + 1);
        body(inner);
        var text = inner.ToString();
        var list = new List<string>();
        foreach (var parameter in parameters.Length == 0 ? [] : parameters.Split([", "], StringSplitOptions.None))
        {
            var name = parameter.Substring(0, parameter.IndexOfAny([':', ' ']));
            list.Add(Reads(text, name) ? parameter : "_" + parameter);
        }

        code.Line($"{head}({string.Join(", ", list)}){result} {{");
        code.Raw(text);
        code.Line("}");
    }

    private static ulong Full(int width) => width >= 64 ? ulong.MaxValue : (1UL << width) - 1;

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Unsigned(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    // A number literal of a long within ±(2^53 − 1); generated code uses bigints beyond.
    private static string Long(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Signed(long value) => value < 0 ? "(" + Long(value) + ")" : Long(value);

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Upper(GesLayoutEncoding encoding) => (new BigInteger(encoding.Lower) + new BigInteger(encoding.MaxIndex)).ToString(CultureInfo.InvariantCulture);

    private static string BigLiteral(BigInteger value) => value.ToString(CultureInfo.InvariantCulture) + "n";

    private static string BigLiteral(long value) => value.ToString(CultureInfo.InvariantCulture) + "n";

    internal static string Hex64(ulong value) => "0x" + GesSchemaLayoutJson.Hex(value) + "n";

    // A binary64 literal that reads back as the same value: the shortest round-trip form, or Infinity, -Infinity, NaN, -0.
    internal static string Num(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        if (value == 0) return BitConverter.DoubleToInt64Bits(value) < 0 ? "-0" : "0";
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains("E") ? text.Replace("E+", "e").Replace("E", "e") : text;
    }

    internal static string Quote(string text) => GesSchemaPlanner.Literal(text, true);
}
