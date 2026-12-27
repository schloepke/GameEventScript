// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// Writes TypeScript models: an exported class per schema with public properties in declared order, an optional field as
// `T | undefined`, a constructor that takes the fields as one object and fills defaults as the other ports do, value equality
// and the conversions to and from GES values and V1 JSON. A closed Tag and Flags are string-literal unions with a constant
// object of their names, a union is a discriminated union `{ kind, value }` with a constant object of its alternatives, and
// nested declarations stand at file level as `<Record>_<Name>`, since ES modules have no nested types. Integers are `number`s
// where their declared range lies within ±(2^53 − 1) and `bigint`s otherwise. Messages convert to and from GES messages, and
// a message set carries one of its members as a discriminated union with typed handlers.
internal sealed partial class GesTypeScriptModelEmitter
{
    // The helper class of the value conversions, which every model file declares.
    private const string Support = "__GesModels";

    // The members of every model record, which no field may take.
    private static readonly string[] Reserved = ["constructor", "equals", "toGesValue", "toStoredValue", "toJson"];

    // The members that every object literal inherits.
    private static readonly string[] Inherited = ["hasOwnProperty", "isPrototypeOf", "propertyIsEnumerable", "toLocaleString", "toString", "valueOf"];

    // Static members that every class has; a schema constant of such a name collides.
    private static readonly string[] StaticReserved = ["name", "length", "prototype", "caller", "arguments"];

    private readonly GesModelLayout _layout;

    // The file-level names declared so far, with their origin.
    private readonly Dictionary<string, string> _declared = new(StringComparer.Ordinal);

    private GesComputedEmitter? _computed;

    private GesTypeScriptModelEmitter(GesModelLayout layout) => _layout = layout;

    // Options that TypeScript models do not support: they hold their own GES value conversions, embed no schema sources and
    // bind no external types.
    internal static void CheckModelOptions(GesSchemaGenerateOptions options)
    {
        if (options.Bindings) throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript models bind no external types; --bindings concerns C# and Swift.");
        if (options.Documents) throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript models read no GES documents; --documents concerns C# and Swift.");
        if (options.Stores) throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript models declare no stores; --stores concerns C# and Swift.");
        if (options.UseModels.Count > 0)
            throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript models share no declarations with another generation; --use-models concerns C# and Swift.");
        if (options.SchemaSet is not null || options.UseSchemaSet is not null)
            throw new GesGeneratorException(GesGeneratorException.Usage, "TypeScript code embeds no schema sources; schema sets concern C# and Swift.");
        if (options.Imports.Count > 0) throw new GesGeneratorException(GesGeneratorException.Usage, "--import concerns Swift; TypeScript files import what they use.");
        if (options.ExtendNamespace is not null) throw new GesGeneratorException(GesGeneratorException.Usage, "Extending namespace components concerns Swift; TypeScript modules have none.");
        if (options.CheckedExclusivity) throw new GesGeneratorException(GesGeneratorException.Usage, "Checked exclusivity concerns Swift classes.");
    }

    internal static GesCodeDocument Emit(GesModelLayout layout, GesSchemaGenerateOptions options)
    {
        var emitter = new GesTypeScriptModelEmitter(layout);
        GesModelPlanner.CheckProtocols(layout, swift: true);
        GesModelPlanner.CheckDecoders(layout);
        var topLevel = GesModelPlanner.TopLevel(layout, swift: true);
        GesTypeScriptEmitter.CheckTopLevel(topLevel);
        var derived = layout.Types.Exists(type => type.Derived.Length > 0);
        if (derived) emitter._computed = GesModelPlanner.ComputedTypeScript(layout, GesTypeScriptEmitter.ComputedHelper, emitter.Big);
        var document = new GesCodeDocument
        {
            Header = GesModelPlanner.Header(layout),
            Space = GesSchemaPlanner.Namespace(options.Namespace, GesTypeScriptEmitter.Keywords),
            TypeScript = true,
            Holds = "model"
        };
        foreach (var type in layout.Types)
            document.Units.Add(new GesCodeUnit(type.Name, code =>
            {
                if (type.Kind == GesSchemaKind.Messages) emitter.MessageSet(code, type);
                else emitter.Record(code, type);
            }));
        foreach (var protocol in layout.Protocols) document.Units.Add(new GesCodeUnit(protocol.Name, code => emitter.Interface(code, protocol)));
        foreach (var handle in layout.Handles)
            document.Units.Add(new GesCodeUnit(GesModelPlanner.HandleName(handle.Name), code => GesTypeScriptHandles.Handle(code, layout.Handles, handle, emitter.Declare), handle: handle.Name));
        foreach (var (name, tags) in GesModelPlanner.TagSets(layout))
            document.Units.Add(new GesCodeUnit(name, code => emitter.Names(code, name, tags, $"the tag set :{name}", $"The tags of the tag set `:{name}`")));
        foreach (var union in GesModelPlanner.Unions(layout))
            document.Units.Add(new GesCodeUnit(union.Union, code => emitter.Declarations(code, union, union.Union, union.Union)));
        var uses = new Uses(layout);
        document.Units.Add(new GesCodeUnit("", code =>
        {
            emitter.Declare(Support, "the helper of the value conversions");
            GesTypeScriptModelSupport.Write(code, uses.Messages, uses.Geometry, uses.Handles, uses.HandleMaps, uses.Flags, uses.Spatial, uses.Failures);
        }));
        if (derived)
        {
            document.Units.Add(new GesCodeUnit("", code =>
            {
                emitter.Declare(GesTypeScriptEmitter.ComputedHelper, "the helper of computed fields");
                emitter.Declare(GesTypeScriptEmitter.ComputedHelper + "Value", "the values of computed fields");
                GesComputedLibrary.WriteTypeScript(
                    code,
                    GesTypeScriptEmitter.ComputedHelper,
                    values: true,
                    GesComputedEmitter.UsesMath(layout.Types.ConvertAll(type => type.Derived)),
                    GesComputedEmitter.UsesSpatial(layout.Types.ConvertAll(type => type.Derived)),
                    GesComputedEmitter.UsesIntegers(layout.Types.ConvertAll(type => type.Derived)),
                    gesValues: true,
                    temporal: GesComputedEmitter.UsesTemporal(layout.Types.ConvertAll(type => type.Derived)));
            }));
        }

        return document;
    }

    // What the models of a layout hold, which decides the sections of the helper class.
    private sealed class Uses
    {
        internal bool Messages;
        internal bool Geometry;
        internal bool Handles;
        internal bool HandleMaps;
        internal bool Flags;
        internal bool Spatial;
        internal readonly bool Failures;

        internal Uses(GesModelLayout layout)
        {
            Messages = layout.Types.Exists(type => type.Kind != GesSchemaKind.Schema);
            Failures = GesModelPlanner.UsesFailures(layout);
            foreach (var type in layout.Types)
                foreach (var field in GesModelPlanner.Fields(type)) Visit(field.Value);
            Spatial = layout.Types.Exists(type => System.Array.Exists(type.Computed, field => field.IsSpatial));
        }

        private void Visit(GesModelPlanValue value)
        {
            switch (value.Kind)
            {
                case GesModelKind.Box or GesModelKind.Disc or GesModelKind.Poly:
                    Geometry = true;
                    break;
                case GesModelKind.Handle:
                    Handles = true;
                    break;
                case GesModelKind.HandleMap:
                    Handles = true;
                    HandleMaps = true;
                    break;
                case GesModelKind.Flags:
                    Flags = true;
                    break;
            }

            if (value.Element is not null) Visit(value.Element);
            if (value.Key is not null) Visit(value.Key);
            foreach (var alternative in value.Alternatives) Visit(alternative);
        }
    }

    // Declares a file-level name, failing when another declaration has it.
    private void Declare(string name, string origin)
    {
        if (_declared.TryGetValue(name, out var first))
            throw new GesGeneratorException(GesGeneratorException.NameCollision, $"{Capital(first)} and {origin} are both generated as the TypeScript declaration '{name}'.");
        _declared.Add(name, origin);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static string Member(string pascal) => GesSchemaPlanner.Camel(pascal);

    // The object that gives no field: `{}` inherits members, so a field with the name of one needs an object without them.
    private static string Empty(List<GesModelPlanField> fields)
        => fields.Exists(field => System.Array.IndexOf(Inherited, Member(field.Base)) >= 0) ? "Object.create(null)" : "{}";

    private static string Quote(string text) => GesTypeScriptEmitter.Quote(text);

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool Identifier(string text) => Regex.IsMatch(text, "^[A-Za-z_$][A-Za-z0-9_$]*$");

    // A comment's text, which must not end the comment early.
    private static string Comment(string text) => text.Replace("*/", "*\\/");

    // Whether an integer is a bigint: unless both bounds are literals within ±(2^53 − 1).
    internal bool Big(GesModelPlanValue value)
    {
        if (value.Kind != GesModelKind.Number || !value.Model.Integer) return false;
        return !(Bound(value.Model.Lower) is { } lower && Bound(value.Model.Upper) is { } upper && lower >= -MaxSafe && upper <= MaxSafe);
    }

    private const double MaxSafe = 9007199254740991;

    // A bound that is a canonical decimal, not a parameter's name.
    private static double? Bound(string? bound)
        => bound is { Length: > 0 } && (bound[0] == '-' || bound[0] is >= '0' and <= '9')
            && double.TryParse(bound, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    // The file-level name of a closed Tag, Flags or union: a named tag set or union by its name, a type within a named union
    // after that union, any other after the record that holds it.
    private static string Name(GesModelPlanValue value, string owner)
    {
        if (value.TagSet.Length > 0) return value.TagSet;
        if (value.Kind == GesModelKind.Union && value.Union.Length > 0) return value.Union;
        if (value.InUnion && value.Holder.Length > 0) return value.Holder.Replace(".", "_") + value.Nested;
        return owner + "_" + value.Nested;
    }

    internal string Type(GesModelPlanValue value, string owner) => Plain(value, owner) + (value.Nullable ? " | undefined" : "");

    private string Plain(GesModelPlanValue value, string owner) => value.Kind switch
    {
        GesModelKind.Boolean => "boolean",
        GesModelKind.Number => Big(value) ? "bigint" : "number",
        GesModelKind.Tag => value.ClosedTag ? Name(value, owner) : "string",
        GesModelKind.Text => "string",
        GesModelKind.Bytes => "Uint8Array",
        GesModelKind.List => Array(Type(value.Element!, owner)),
        GesModelKind.Values => "GesValue[]",
        GesModelKind.Map => "GesValueMap",
        GesModelKind.TypeValue => "GesTypeReference",
        GesModelKind.Handler => "GesMessageSignature",
        GesModelKind.HandlerSet => "GesHandlerSet",
        GesModelKind.Dependent => "GesValue",
        GesModelKind.Dice => "number[]",
        GesModelKind.Point => "GesPoint",
        GesModelKind.Vector => "GesVector",
        GesModelKind.Box => "GesBox",
        GesModelKind.Poly => "GesPoly",
        GesModelKind.Disc => "GesDisc",
        GesModelKind.Temporal => GesTemporalPlan.TypeName(value.Model.Temporal),
        GesModelKind.Schema => value.Model.Schema,
        GesModelKind.Handle => GesModelPlanner.HandleName(value.Model.Handle),
        GesModelKind.HandleMap => $"[{Plain(value.Key!, owner)}, {Type(value.Element!, owner)}][]",
        GesModelKind.Flags => $"Set<{Name(value, owner)}>",
        GesModelKind.Nothing => "undefined",
        GesModelKind.Failure => value.HasDetails ? $"GesModelFailure<{Plain(value.Alternatives[0], owner)}, {Plain(value.Alternatives[1], owner)}>" : Plain(value.Alternatives[0], owner),
        _ => Name(value, owner)
    };

    private static string Array(string element) => (element.Contains(" | ") ? "(" + element + ")" : element) + "[]";

    // The value of a field that its constructor parameter leaves out, where the field has no default: empty for a list, bytes,
    // Dice, Flags, a handle Map, free data in a List and a handler set, nothing for a dependent value; null where it is required.
    private static string? Zero(GesModelPlanValue value) => value.Nullable ? null : value.Kind switch
    {
        GesModelKind.List or GesModelKind.Dice or GesModelKind.HandleMap or GesModelKind.Values => "[]",
        GesModelKind.Bytes => "new Uint8Array(0)",
        GesModelKind.Flags => "new Set()",
        GesModelKind.HandlerSet => "new GesHandlerSet([])",
        GesModelKind.Dependent => "GesValue.nothing",
        _ => null
    };

    // A literal default as a native value; a record calls the constructor of its model with the fields the literal names.
    private string Native(GesModelPlanValue value, GesLayoutDefault fallback, string owner) => fallback.Kind switch
    {
        _ when GesModelPlanner.Fill(value, fallback)
            => $"Array.from({{ length: {N(value.Model.Max!.Value)} }}, (): {Type(value.Element!, owner)} => {Native(value.Element!, fallback, owner)})",
        GesSchemaDefaultKind.Boolean => fallback.Boolean ? "true" : "false",
        GesSchemaDefaultKind.Text when value.Kind == GesModelKind.Temporal => $"{GesTemporalPlan.TypeName(value.Model.Temporal)}.parse({Quote(fallback.Value)})!",
        GesSchemaDefaultKind.Tag or GesSchemaDefaultKind.Text => Quote(fallback.Value),
        GesSchemaDefaultKind.Record => RecordNative(value, fallback),
        GesSchemaDefaultKind.Empty => value.Kind == GesModelKind.Map ? "new GesValueMap([], [])" : "[]",
        _ => GesModelPlanner.Number(value, fallback) + (Big(value) ? "n" : "")
    };

    private string RecordNative(GesModelPlanValue value, GesLayoutDefault fallback)
    {
        var schema = value.Model.Schema;
        if (_layout.Type(schema).Fields.Count == 0) return $"new {schema}()";
        var entries = GesModelPlanner.Entries(_layout, value, fallback);
        return $"new {schema}({{ {string.Join(", ", entries.ConvertAll(entry => $"{Member(entry.Field.Base)}: {Native(entry.Field.Value, entry.Value, schema)}"))} }})";
    }

    private static string Unit(GesModelPlanValue value) => "GesQuantityUnit." + value.Model.Unit;

    // The version kind of a handle type, which decides whether its model drops a version.
    private bool Versioned(string handle) => GesTypeScriptHandles.VersionType(_layout.Handles.Find(candidate => candidate.Name == handle)!.Version) is not null;

    // Converts a native value to a GES value; `stored` names the Boolean that chooses a nested record's stored value.
    private string Encode(GesModelPlanValue value, string owner, string expression, string stored, int depth = 0, bool nullable = true)
    {
        var v = "v" + N(depth);
        if (nullable && value.Nullable) return $"{Support}.present({expression}, ({v}) => {Encode(value, owner, v, stored, depth + 1, false)})";
        return value.Kind switch
        {
            GesModelKind.Boolean => $"GesValue.boolean({expression})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $"GesValue.percentage({expression})",
            GesModelKind.Number when value.Model.Integer => Big(value) ? $"GesValue.integer({expression}, {Unit(value)})" : $"{Support}.integerValue({expression}, {Unit(value)})",
            GesModelKind.Number => $"GesValue.float({expression}, {Unit(value)})",
            GesModelKind.Text => $"GesValue.text({expression})",
            GesModelKind.Tag => $"{Support}.tagValue({expression})",
            GesModelKind.Bytes => $"GesValue.bytes({expression})",
            GesModelKind.List => $"GesValue.list({expression}.map(({v}) => {Encode(value.Element!, owner, v, stored, depth + 1)}))",
            GesModelKind.Dice => $"{Support}.diceValue({expression})",
            GesModelKind.Values => $"GesValue.list({expression})",
            GesModelKind.Map => $"{Support}.mapValue({expression})",
            GesModelKind.TypeValue => $"GesValue.type({expression})",
            GesModelKind.Handler => $"GesValue.handler({expression})",
            GesModelKind.HandlerSet => $"GesValue.handlerSet({expression})",
            GesModelKind.Dependent => expression,
            GesModelKind.Point => $"{Support}.pointValue({expression}, {Unit(value)})",
            GesModelKind.Vector => $"{Support}.vectorValue({expression}, {Unit(value)})",
            GesModelKind.Box => $"{Support}.boxValue({expression}, {Unit(value)})",
            GesModelKind.Disc => $"{Support}.discValue({expression}, {Unit(value)})",
            GesModelKind.Poly => $"{Support}.polyValue({expression}, {Unit(value)})",
            GesModelKind.Temporal => $"GesValue.{GesTemporalPlan.Camel(value.Model.Temporal)}({expression})",
            GesModelKind.Schema => $"{expression}.__value({stored})",
            GesModelKind.Handle => Versioned(value.Model.Handle) && !value.Model.Versioned
                ? $"GesValue.handle({expression}.withoutVersion().toGesHandle())"
                : $"GesValue.handle({expression}.toGesHandle())",
            GesModelKind.HandleMap
                => $"{Support}.handleMapValue({expression}, ({v}) => {Encode(value.Key!, owner, v, stored, depth + 1)}, ({v}) => {Encode(value.Element!, owner, v, stored, depth + 1)})",
            GesModelKind.Flags => $"{Support}.flagsValue({expression}, {Name(value, owner)})",
            GesModelKind.Nothing => "GesValue.nothing",
            GesModelKind.Failure when value.HasDetails => $"{Support}.failureValue({expression}.tag, {Encode(value.Alternatives[1], owner, expression + ".details", stored, depth)})",
            GesModelKind.Failure => $"{Support}.failureValue({expression})",
            _ => $"{Name(value, owner)}.__value({expression}, {stored})"
        };
    }

    // Reads a GES value as a native value, or throws GesWireError at `path`; `expression` is evaluated more than once, so it
    // is a name.
    private string Read(GesModelPlanValue value, string owner, string expression, string path, int depth = 0, bool nullable = true)
    {
        if (nullable && value.Nullable) return $"({(value.TakesFailure ? $"{Support}.absent({expression})" : expression + ".isNothing")} ? undefined : {Read(value, owner, expression, path, depth, false)})";
        return value.Kind switch
        {
            GesModelKind.Boolean => $"{Support}.readBoolean({expression}, {path})",
            GesModelKind.Number when value.Model.Type == "Percentage" => $"{Support}.readPercentage({expression}, {path})",
            GesModelKind.Number when value.Model.Integer => $"{Support}.{(Big(value) ? "readBigInteger" : "readInteger")}({expression}, {path}, {Unit(value)})",
            GesModelKind.Number => $"{Support}.readNumber({expression}, {path}, {Unit(value)})",
            GesModelKind.Text => $"{Support}.readText({expression}, {path})",
            GesModelKind.Tag when value.ClosedTag => $"{Support}.readClosedTag({expression}, {path}, {Name(value, owner)})",
            GesModelKind.Tag => $"{Support}.readTag({expression}, {path})",
            GesModelKind.Bytes => $"{Support}.readBytes({expression}, {path})",
            GesModelKind.List => $"{Support}.readList({expression}, {path}, {Lambda(value.Element!, owner, depth)})",
            GesModelKind.Dice => $"{Support}.readDice({expression}, {path})",
            GesModelKind.Values => $"{Support}.readValues({expression}, {path})",
            GesModelKind.Map => $"{Support}.readMap({expression}, {path})",
            GesModelKind.TypeValue => $"{Support}.readType({expression}, {path})",
            GesModelKind.Handler => $"{Support}.readHandler({expression}, {path})",
            GesModelKind.HandlerSet => $"{Support}.readHandlerSet({expression}, {path})",
            GesModelKind.Dependent => expression,
            GesModelKind.Point => $"{Support}.readPoint({expression}, {path}, {Unit(value)})",
            GesModelKind.Vector => $"{Support}.readVector({expression}, {path}, {Unit(value)})",
            GesModelKind.Box => $"{Support}.readBox({expression}, {path}, {Unit(value)})",
            GesModelKind.Disc => $"{Support}.readDisc({expression}, {path}, {Unit(value)})",
            GesModelKind.Poly => $"{Support}.readPoly({expression}, {path}, {Unit(value)})",
            GesModelKind.Temporal => $"({expression}.{GesTemporalPlan.Camel(value.Model.Temporal)}Value ?? {Support}.fail({expression}, {path}))",
            GesModelKind.Schema => $"{value.Model.Schema}.__read({expression}, {path})",
            GesModelKind.Handle => Handle(value, expression, path),
            GesModelKind.HandleMap => $"{Support}.readHandleMap({expression}, {path}, {Lambda(value.Key!, owner, depth)}, {Lambda(value.Element!, owner, depth)})",
            GesModelKind.Flags => $"{Support}.readFlags({expression}, {path}, {Name(value, owner)})",
            GesModelKind.Nothing => $"{Support}.readNothing({expression}, {path})",
            GesModelKind.Failure => $"{Support}.{(value.HasDetails ? "readReason" : "readFailure")}({expression}, {path}, {string.Join(", ", value.Alternatives.ConvertAll(part => Lambda(part, owner, depth)))})",
            _ => $"{Name(value, owner)}.__read({expression}, {path})"
        };
    }

    // A read of a handle: one of its type, with a version where the field carries it, and without one where the type has one
    // and the field does not.
    private string Handle(GesModelPlanValue value, string expression, string path)
    {
        var type = GesModelPlanner.HandleName(value.Model.Handle);
        var versioned = Versioned(value.Model.Handle);
        var read = $"{Support}.readHandle({expression}, {path}, {type}.matching, {(versioned && value.Model.Versioned ? "true" : "false")})";
        return versioned && !value.Model.Versioned ? read + ".withoutVersion()" : read;
    }

    // A function that reads an element at its path, whose path parameter starts with `_` where the read does not use it.
    private string Lambda(GesModelPlanValue value, string owner, int depth)
    {
        var x = "x" + N(depth);
        var p = "p" + N(depth);
        var body = Read(value, owner, x, p, depth + 1);
        var path = GesTypeScriptEmitter.Reads(body, p) ? p : "_" + p;
        return $"({x}: GesValue, {path}: string) => {body}";
    }

    // Whether two native values are equal, as a TypeScript condition.
    private string Equal(GesModelPlanValue value, string owner, string left, string right, int depth = 0, bool nullable = true)
    {
        if (value.Kind is GesModelKind.Boolean or GesModelKind.Number or GesModelKind.Text or GesModelKind.Tag or GesModelKind.Nothing || (value.Kind == GesModelKind.Failure && !value.HasDetails))
            return $"{left} === {right}";
        var x = "x" + N(depth);
        var y = "y" + N(depth);
        if (nullable && value.Nullable) return $"{Support}.sameOptional({left}, {right}, ({x}, {y}) => {Equal(value, owner, x, y, depth + 1, false)})";
        return value.Kind switch
        {
            GesModelKind.Bytes => $"GesWireRules.sameBytes({left}, {right})",
            GesModelKind.List => $"{Support}.sameList({left}, {right}, ({x}, {y}) => {Equal(value.Element!, owner, x, y, depth + 1)})",
            GesModelKind.Dice => $"{Support}.sameList({left}, {right}, ({x}, {y}) => {x} === {y})",
            GesModelKind.Values => $"{Support}.sameList({left}, {right}, ({x}, {y}) => {x}.equals({y}))",
            GesModelKind.HandleMap => $"{Support}.sameEntries({left}, {right}, ({x}, {y}) => {Equal(value.Element!, owner, x, y, depth + 1)})",
            GesModelKind.Flags => $"{Support}.sameSet({left}, {right})",
            GesModelKind.Union => $"{Name(value, owner)}.__equal({left}, {right})",
            GesModelKind.Failure => $"{left}.tag === {right}.tag && {Equal(value.Alternatives[1], owner, left + ".details", right + ".details", depth + 1)}",
            _ => $"{left}.equals({right})"
        };
    }

    // The interface of a schema whose fields others take unchanged with `with`.
    private void Interface(GesSchemaPlanner.Code code, GesModelProtocol protocol)
    {
        var name = GesModelPlanner.ProtocolName(_layout, protocol.Name, swift: true);
        Declare(name, "the interface of :" + protocol.Name);
        var refines = protocol.Takes.ConvertAll(taken => GesModelPlanner.ProtocolName(_layout, taken, swift: true));
        code.Line($"/** The fields of the schema `:{protocol.Name}`, which every model type that takes them unchanged with `with` has. */");
        code.Open($"export interface {name}{(refines.Count > 0 ? " extends " + string.Join(", ", refines) : "")} {{");
        foreach (var field in GesModelPlanner.Fields(new GesModelType { Name = protocol.Name, Fields = protocol.Fields }))
        {
            code.Line($"/** `{Comment(field.Field.Name + ": " + GesModelPlanner.Describe(_layout, field.Field))}`. */");
            code.Line($"readonly {Member(field.Base)}: {Type(field.Value, protocol.Name)};");
        }

        code.Close();
    }

    // A record: a schema or a message, with its constants, fields, computed fields, constructor, equality and conversions, and
    // after it the declarations of its nested types.
    private void Record(GesSchemaPlanner.Code code, GesModelType type)
    {
        var name = type.Name;
        var message = type.Kind == GesSchemaKind.Message;
        var fields = GesModelPlanner.Fields(type);
        var names = new List<(string, string)>();
        foreach (var reserved in Reserved) names.Add((reserved, "the generated member " + reserved));
        if (message) names.Add(("toMessage", "the generated member toMessage"));
        foreach (var field in fields) names.Add((Member(field.Base), (field.Tag ? "the tag " : "the field ") + field.Field.Name));
        GesComputedEmitter.Names(type.Derived, name, swift: true, names);
        GesSchemaPlanner.Unique(name, names);
        var statics = new List<(string, string)>
        {
            ("schemaHash", "the schema hash"), ("__names", "the generated member __names"), ("__read", "the generated member __read")
        };
        if (message)
        {
            statics.Add(("fromMessage", "the generated member fromMessage"));
            statics.Add(("__readMessage", "the generated member __readMessage"));
        }
        else
        {
            statics.Add(("schemaName", "the schema name"));
            statics.Add(("fromGesValue", "the generated member fromGesValue"));
            statics.Add(("fromJson", "the generated member fromJson"));
            if (type.Computed.Length > 0) statics.Add(("__keys", "the generated member __keys"));
        }

        foreach (var conversion in type.Conversions) statics.Add(("from" + conversion.Source, "the conversion from :" + conversion.Source));
        foreach (var field in fields)
            if (field.Field.Default is { Kind: GesSchemaDefaultKind.Record })
            {
                statics.Add((GesSchemaPlanner.Private(field.Base, "default"), "the record default of " + field.Field.Name));
                statics.Add((GesSchemaPlanner.Private(field.Base, "held"), "the record default of " + field.Field.Name));
            }

        foreach (var constant in type.Constants)
        {
            if (System.Array.IndexOf(StaticReserved, constant.Name) >= 0)
                throw new GesGeneratorException(GesGeneratorException.NameCollision, $"In '{name}', the let {constant.Name} takes the name of a member that every TypeScript class has.");
            statics.Add((constant.Name, "the let " + constant.Name));
        }

        GesSchemaPlanner.Unique(name, statics);
        Declare(name, message ? $"the message {type.Declared}" : $"the schema :{type.Declared}");
        var adopted = GesModelPlanner.Adopted(_layout, type, swift: true);
        code.Line(message
            ? $"/** The model of the message `{type.Declared}`: its arguments and a Boolean per tag, a plain value that is never encoded. */"
            : $"/** The model of the schema `:{type.Declared}`: a plain value that is never encoded. */");
        code.Open($"export class {name}{(adopted.Count > 0 ? " implements " + string.Join(", ", adopted) : "")} {{");
        code.Line(message
            ? $"/** The hash of the message `{type.Declared}`, which wire code of it carries too; a test that compares it notices stale generated code. */"
            : $"/** The hash of the schema `:{type.Declared}`, which wire records of it carry too; a test that compares it notices stale generated code. */");
        code.Line($"static readonly schemaHash: bigint = {GesTypeScriptEmitter.Hex64(type.Hash)};");
        if (!message)
        {
            code.Line($"/** The name of the schema `:{type.Declared}`, which a resolver that answers this model names. */");
            code.Line($"static readonly schemaName = {Quote(type.Declared)};");
        }

        GesTypeScriptEmitter.Lets(code, type.Constants);
        FieldNames(code, type, fields);
        foreach (var field in fields)
        {
            code.Line($"/** `{Comment(field.Field.Name + ": " + GesModelPlanner.Describe(_layout, field.Field))}`. */");
            code.Line($"{Member(field.Base)}: {Type(field.Value, name)};");
        }

        _computed?.Members(code, name, type.Derived, "");
        Constructor(code, type, fields, null);
        Equality(code, name, fields, null);
        if (message) MessageConversions(code, type, fields);
        else Conversions(code, type, fields);
        ReadRecord(code, type, fields, null);
        RecordDefaults(code, type, fields);
        code.Close();
        foreach (var field in fields) Declarations(code, field.Value, name, null);
    }

    // The field names in declared order, which reading checks the keys of a Map against, and with the computed fields those
    // that a value carries.
    private static void FieldNames(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields)
    {
        code.Line("/** @internal The fields in declared order. */");
        code.Line($"static readonly __names: readonly string[] = [{string.Join(", ", fields.ConvertAll(field => Quote(field.Field.Name)))}];");
        if (type.Kind != GesSchemaKind.Schema || type.Computed.Length == 0) return;
        code.Line("/** @internal The fields and then the computed fields, as a value carries them. */");
        code.Line($"static readonly __keys: readonly string[] = [...{type.Name}.__names, {string.Join(", ", System.Array.ConvertAll(type.Computed, field => Quote(field.Name)))}];");
    }

    // The constructor, which takes the fields as one object: a field without a default and without a value of its own is
    // required, a field with a default takes it where the object leaves the field out, and a field that names a sibling
    // takes that sibling's value. A message set takes its carried message first.
    private void Constructor(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields, string? carried)
    {
        var name = type.Name;
        var parameters = new List<string>();
        var required = false;
        foreach (var field in fields)
        {
            var member = Member(field.Base);
            var sibling = GesModelPlanner.Sibling(fields, field) is not null;
            if (!sibling && field.Field.Default is null && Zero(field.Value) is null && !field.Value.Nullable)
            {
                required = true;
                parameters.Add($"{member}: {Type(field.Value, name)}");
            }
            else parameters.Add($"{member}?: {Plain(field.Value, name)} | undefined");
        }

        var siblings = fields.Exists(field => GesModelPlanner.Sibling(fields, field) is not null);
        code.Blank();
        code.Line("/**");
        code.Line(carried is not null ? " * Creates a set that carries a message, with its parameters." : " * Creates a record from its fields.");
        if (carried is not null) code.Line(" * @param message - The carried message.");
        if (fields.Count > 0)
            code.Line($" * @param fields - The {(carried is not null ? "parameters" : "fields")}; one left out is undefined, a list empty and one with a default takes it{(siblings ? ", where one that names a sibling takes the sibling's value" : "")}.");
        code.Line(" */");
        var list = new List<string>();
        if (carried is not null) list.Add($"message: {carried}");
        if (fields.Count > 0) list.Add($"fields: {{ {string.Join("; ", parameters)} }}{(required ? "" : " = " + Empty(fields))}");
        code.Open($"constructor({string.Join(", ", list)}) {{");
        if (carried is not null) code.Line("this.message = message;");
        foreach (var index in GesModelPlanner.ReadOrder(fields))
        {
            var field = fields[index];
            var member = Member(field.Base);
            string assigned;
            if (GesModelPlanner.Sibling(fields, field) is { } named) assigned = $"fields.{member} ?? this.{Member(fields[named].Base)}";
            else if (field.Field.Default is { } fallback)
                assigned = field.Value.Nullable ? $"{Quote(member)} in fields ? fields.{member} : {Native(field.Value, fallback, name)}" : $"fields.{member} ?? {Native(field.Value, fallback, name)}";
            else if (Zero(field.Value) is { } zero) assigned = $"fields.{member} ?? {zero}";
            else assigned = $"fields.{member}";
            code.Line($"this.{member} = {assigned};");
        }

        code.Close();
    }

    // Value equality over every field, and the carried message of a set.
    private void Equality(GesSchemaPlanner.Code code, string name, List<GesModelPlanField> fields, string? carried)
    {
        var terms = new List<string>();
        if (carried is not null) terms.Add($"{carried}.__equal(this.message, other.message)");
        foreach (var field in fields) terms.Add(Equal(field.Value, name, "this." + Member(field.Base), "other." + Member(field.Base)));
        code.Blank();
        code.Line("/** Whether another instance holds equal values; numbers compare by value, lists element by element and handles by identity. */");
        code.Open($"equals(other: {name}): boolean {{");
        if (terms.Count == 0) code.Line($"return other instanceof {name};");
        else
        {
            code.Line("return (");
            code.Line("    this === other ||");
            for (var index = 0; index < terms.Count; index++) code.Line($"    {(index == 0 ? "(" : "")}{terms[index]}{(index == terms.Count - 1 ? ")" : " &&")}");
            code.Line(");");
        }

        code.Close();
    }

    // The GES value conversions of a schema's model: the full and the stored value, V1 JSON and the projections.
    private void Conversions(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields)
    {
        var name = type.Name;
        code.Blank();
        code.Line("/** The record as a plain GES Record of its fields, as `GesSchemaValues` decodes the bytes of the record, with the computed fields at every depth. */");
        code.Line("toGesValue(): GesValue {");
        code.Line("    return this.__value(false);");
        code.Line("}");
        code.Blank();
        code.Line("/**");
        code.Line(" * The record as a plain GES Record of only its stored fields, at every depth, as an internal store keeps it: the value a");
        code.Line(" * resolver answers. The host computes the computed fields.");
        code.Line(" */");
        code.Line("toStoredValue(): GesValue {");
        code.Line("    return this.__value(true);");
        code.Line("}");
        code.Blank();
        code.Line("/**");
        code.Line(" * The record's full value as compact V1 value JSON (specs/MessageFormat.md).");
        code.Line(" * @throws {@link GesMessageFormatError} for a value without a portable JSON form.");
        code.Line(" */");
        code.Line("toJson(): string {");
        code.Line("    return this.toGesValue().toJson();");
        code.Line("}");
        code.Blank();
        code.Line("/**");
        code.Line(" * Reads a Record of this schema, or a Map of only its fields, as `GesSchemaValues` encodes it; computed fields it carries");
        code.Line(" * are ignored and fields it leaves out take their defaults.");
        code.Line(" * @throws {@link GesWireError} with `wire.typeMismatch`, `wire.nothingValue` or `wire.missingField` at the path of a field that does not convert.");
        code.Line(" */");
        code.Line($"static fromGesValue(value: GesValue): {name} {{");
        code.Line($"    return {name}.__read(value, \"\");");
        code.Line("}");
        code.Blank();
        code.Line("/**");
        code.Line(" * Reads V1 value JSON of a Record of this schema.");
        code.Line(" * @throws {@link GesMessageFormatError} for invalid JSON, or {@link GesWireError} for a value that does not convert.");
        code.Line(" */");
        code.Line($"static fromJson(json: string): {name} {{");
        code.Line($"    return {name}.fromGesValue(GesValue.fromJson(json));");
        code.Line("}");
        foreach (var conversion in type.Conversions)
        {
            var paths = string.Join(", ", conversion.Paths.ConvertAll(path => "[" + string.Join(", ", path.ConvertAll(Quote)) + "]"));
            code.Blank();
            code.Line($"/** Narrows a `:{conversion.Source}` to this projection: every taken field along its path, absent where an optional Record on the path is absent. */");
            code.Open($"static from{conversion.Source}(source: {conversion.Source}): {name} {{");
            code.Line($"return {name}.__read({Support}.select(source.__value(false), {Quote(type.Declared)}, {name}.__names, [{paths}]), \"\");");
            code.Close();
        }

        var absentable = GesModelPlanner.Absentable(type, fields);
        var values = fields.ConvertAll(field => Encode(field.Value, name, "this." + Member(field.Base), "stored"));
        code.Blank();
        code.Line("/** @internal The full value, or with `stored` the value without computed fields at every depth. */");
        GesTypeScriptEmitter.Function(code, "__value", "stored: boolean", ": GesValue", inner =>
        {
            var keys = $"{name}.__{(type.Computed.Length > 0 ? "keys" : "names")}";
            var record = $"{Support}.record({Quote(type.Declared)}, {keys}, values, [{string.Join(", ", absentable.ConvertAll(index => N(index)))}])";
            if (values.Count == 0 && type.Computed.Length == 0)
            {
                inner.Line($"return GesValue.record({Quote(type.Declared)}, []);");
                return;
            }

            inner.Line("const values: GesValue[] = [");
            foreach (var value in values) inner.Line($"    {value},");
            inner.Line("];");
            if (type.Computed.Length > 0)
            {
                inner.Line($"if (stored) return {Support}.record({Quote(type.Declared)}, {name}.__names, values, [{string.Join(", ", absentable.ConvertAll(index => N(index)))}]);");
                foreach (var field in type.Computed)
                {
                    var unit = "GesQuantityUnit." + GesSchemaLayoutBuilder.UnitName(field.Kind, field.Unit);
                    var exact = _computed!.ValueOf("this", name, field);
                    inner.Line(field.IsSpatial
                        ? $"values.push({Support}.spatialValue({exact}, {unit}));"
                        : $"values.push({GesTypeScriptEmitter.ComputedHelper}.gesValue({exact}, {unit}));");
                }
            }

            inner.Line($"return {record};");
        });
    }

    // Reads a Record of the type's fields: each in read order with its default, then the record; a set takes its carried
    // message too.
    private void ReadRecord(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields, string? carried)
    {
        var name = type.Name;
        code.Blank();
        code.Line("/** @internal Reads a Record or a Map of the fields, or throws GesWireError at the path of a field that does not convert. */");
        var parameters = "value: GesValue, path: string" + (carried is not null ? $", message: {carried}" : "");
        GesTypeScriptEmitter.Function(code, "static __read", parameters, ": " + name, inner =>
        {
            var checks = PackedChecks(type, fields);
            inner.Line(fields.Count == 0
                ? $"{Support}.fields(value, {Quote(type.Declared)}, {name}.__names, path);"
                : $"const fields = {Support}.fields(value, {Quote(type.Declared)}, {name}.__names, path);");
            foreach (var index in GesModelPlanner.ReadOrder(fields))
            {
                var field = fields[index];
                var literal = Quote(field.Field.Name);
                var held = "value" + N(index);
                var missing = field.Value.Nullable ? $"fields.get({literal}) ?? GesValue.nothing" : $"{Support}.required(fields, {literal}, path)";
                inner.Line($"const {held} = {Held(type, fields, index, missing)};");
                inner.Line($"const field{N(index)} = {Read(field.Value, name, held, $"{Support}.path(path, {literal})")};");
                if (checks[index] is { } check)
                    inner.Line($"if (!({check.Replace("@", "field" + N(index))})) throw new GesWireError(GesWireError.outOfRange, {Support}.path(path, {literal}));");
            }

            var arguments = new List<string>();
            if (carried is not null) arguments.Add("message");
            if (fields.Count > 0)
            {
                var entries = new List<string>();
                for (var index = 0; index < fields.Count; index++) entries.Add($"{Member(fields[index].Base)}: field{N(index)}");
                arguments.Add("{ " + string.Join(", ", entries) + " }");
            }

            var kept = GesModelPlanner.Kept(fields);
            if (kept.Count == 0) inner.Line($"return new {name}({string.Join(", ", arguments)});");
            else
            {
                inner.Line($"const record = new {name}({string.Join(", ", arguments)});");
                foreach (var index in kept) inner.Line($"record.{Member(fields[index].Base)} = field{N(index)};");
                inner.Line("return record;");
            }
        });
    }

    // The GES value that a field left out of a Record or Map takes: its literal default, the value read for the sibling it
    // names, or else `missing`. A record default reads the value its class builds once.
    private string Held(GesModelType type, List<GesModelPlanField> fields, int index, string missing)
    {
        var field = fields[index];
        var key = $"fields.get({Quote(field.Field.Name)})";
        return field.Field.Default switch
        {
            null => missing,
            { Kind: GesSchemaDefaultKind.Field } => $"{key} ?? value{N(GesModelPlanner.Sibling(fields, field)!.Value)}",
            { Kind: GesSchemaDefaultKind.Tag } fallback when !GesModelPlanner.Fill(field.Value, fallback) => $"{key} ?? {Support}.tagValue({Quote(fallback.Value)})",
            { Kind: GesSchemaDefaultKind.Record } => $"{key} ?? {type.Name}.{GesSchemaPlanner.Private(field.Base, "default")}",
            { Kind: GesSchemaDefaultKind.Empty } => $"{key} ?? {(field.Value.Kind == GesModelKind.Map ? "GesValue.map([])" : "GesValue.list([])")}",
            { } fallback => $"{key} ?? {Encode(field.Value, type.Name, Native(field.Value, fallback, type.Name), "false", nullable: false)}"
        };
    }

    // The GES values of a type's record defaults, built once on first use, so that a left-out record field neither creates a
    // model nor encodes one on every read.
    private void RecordDefaults(GesSchemaPlanner.Code code, GesModelType type, List<GesModelPlanField> fields)
    {
        foreach (var field in fields)
        {
            if (field.Field.Default is not { Kind: GesSchemaDefaultKind.Record } fallback) continue;
            var value = Encode(field.Value, type.Name, Native(field.Value, fallback, type.Name), "false", nullable: false);
            code.Blank();
            code.Line($"private static {GesSchemaPlanner.Private(field.Base, "held")}: GesValue | undefined;");
            code.Blank();
            code.Line($"/** @internal The value of the record default of `{field.Field.Name}`, built once. */");
            code.Open($"static get {GesSchemaPlanner.Private(field.Base, "default")}(): GesValue {{");
            code.Line($"return ({type.Name}.{GesSchemaPlanner.Private(field.Base, "held")} ??= {value});");
            code.Close();
        }
    }

    // The tests of a packed model's fields by index, with `@` for the value, null where every value fits or the model is not
    // packed, so that reading a value outside its field fails with wire.outOfRange as the other ports' setters would trap.
    private string?[] PackedChecks(GesModelType type, List<GesModelPlanField> fields)
    {
        var checks = new string?[fields.Count];
        if (type.Packed is null) return checks;
        var bits = GesCSharpEmitter.PackedLayout(type.Packed, type.Packed.Type(type.Name));
        for (var index = 0; index < fields.Count; index++)
        {
            var encoding = bits[index].Field.Encoding;
            var big = Big(fields[index].Value) ? "n" : "";
            checks[index] = encoding.Kind switch
            {
                GesLayoutKind.Integer when !encoding.Wrapping
                    => $"@ >= {N(encoding.Lower)}{big} && @ <= {(new System.Numerics.BigInteger(encoding.Lower) + encoding.MaxIndex).ToString(CultureInfo.InvariantCulture)}{big}",
                GesLayoutKind.Quantized when encoding.Wrapping
                    => $"{Support}.fits(() => GesWireRules.wrappedQuantizedIndex(@, {N(encoding.TenPower)}, {N(encoding.Numerator)}, {N(encoding.Lower)}, {(encoding.MaxIndex + 1).ToString(CultureInfo.InvariantCulture)}, \"\"))",
                GesLayoutKind.Quantized => $"@ >= {GesTypeScriptEmitter.Num(encoding.LowerValue)} && @ <= {GesTypeScriptEmitter.Num(encoding.UpperValue)}",
                _ => null
            };
        }

        return checks;
    }

    // A string-literal union of names and a constant object of them by name: a closed Tag, a named tag set or Flags.
    private void Names(GesSchemaPlanner.Code code, string name, List<string> tags, string origin, string summary)
    {
        Declare(name, origin);
        code.Line($"/** {summary}, as their names without `#`. */");
        code.Line($"export type {name} = {string.Join(" | ", tags.ConvertAll(Quote))};");
        code.Blank();
        code.Line($"/** {summary} by name, in declared order. */");
        code.Line($"export const {name} = {{ {string.Join(", ", tags.ConvertAll(tag => (Identifier(tag) ? tag : Quote(tag)) + ": " + Quote(tag)))} }} as const;");
    }

    // The nested declarations of a value: closed Tags, Flags and unions in it, its elements and alternatives. Those of a named
    // union belong to the unit of that union, which passes its name.
    private void Declarations(GesSchemaPlanner.Code code, GesModelPlanValue value, string owner, string? union)
    {
        if (value.InUnion && (union is null || (value.Union.Length > 0 && value.Union != union))) return;
        if (value.ClosedTag)
        {
            if (value.TagSet.Length > 0) return;
            code.Blank();
            Names(code, Name(value, owner), value.Model.Tags, $"the tags of {owner}.{value.Nested}", "The tags");
        }
        else if (value.Kind == GesModelKind.Flags)
        {
            code.Blank();
            Names(code, Name(value, owner), value.Model.Tags, $"the flags of {owner}.{value.Nested}", "The flags");
        }
        else if (value.Kind == GesModelKind.Union)
        {
            if (value.Union.Length == 0 || value.Union == union) Union(code, value, owner, union is not null && value.Union == union);
            foreach (var alternative in value.Alternatives) Declarations(code, alternative, owner, union);
        }
        else if (value.Kind == GesModelKind.Failure) Declarations(code, value.Alternatives[0], owner, union);
        else if (value.Element is not null) Declarations(code, value.Element, owner, union);
    }

    // A union: a discriminated union of its alternatives and a constant object that creates each and converts them.
    private void Union(GesSchemaPlanner.Code code, GesModelPlanValue value, string owner, bool top)
    {
        var name = Name(value, owner);
        Declare(name, top ? "the union :" + value.Union : $"the alternatives of {owner}.{value.Nested}");
        var cases = new List<(string, string)> { ("__value", "the generated member __value"), ("__read", "the generated member __read"), ("__equal", "the generated member __equal") };
        foreach (var alternative in value.Alternatives) cases.Add((Member(alternative.Label), "the alternative " + alternative.Label));
        GesSchemaPlanner.Unique(name, cases);
        if (!top) code.Blank();
        code.Line(top ? $"/** The union `:{value.Union}`: one of its alternatives, by `kind`. */" : "/** The alternatives, one of them by `kind`. */");
        code.Line($"export type {name} =");
        for (var index = 0; index < value.Alternatives.Count; index++)
        {
            var alternative = value.Alternatives[index];
            code.Line($"    | {{ readonly kind: {Quote(Member(alternative.Label))}; readonly value: {Type(alternative, owner)} }}{(index == value.Alternatives.Count - 1 ? ";" : "")}");
        }

        code.Blank();
        code.Line(top ? $"/** The alternatives of the union `:{value.Union}`. */" : "/** Creates and converts the alternatives. */");
        code.Open($"export const {name} = {{");
        foreach (var alternative in value.Alternatives)
        {
            var kind = Member(alternative.Label);
            code.Line($"/** The alternative `{alternative.Label}`. */");
            code.Open($"{kind}(value: {Type(alternative, owner)}): {name} {{");
            code.Line($"return {{ kind: {Quote(kind)}, value }};");
            code.Close("},");
        }

        code.Line("/** @internal */");
        Method(code, "__value", $"value: {name}, stored: boolean", ": GesValue", inner =>
        {
            inner.Line("switch (value.kind) {");
            foreach (var alternative in value.Alternatives)
            {
                inner.Line($"    case {Quote(Member(alternative.Label))}:");
                inner.Line($"        return {Encode(alternative, owner, "value.value", "stored")};");
            }

            inner.Line("}");
        });
        code.Line("/** @internal Reads the first alternative that the value converts to, in declared order. */");
        Method(code, "__read", $"value: GesValue, path: string", ": " + name, inner =>
        {
            inner.Line("return (");
            foreach (var alternative in value.Alternatives)
                inner.Line($"    {Support}.attempt((): {name} => ({{ kind: {Quote(Member(alternative.Label))}, value: {Read(alternative, owner, "value", "path")} }})) ??");
            inner.Line($"    {Support}.fail(value, path)");
            inner.Line(");");
        });
        code.Line("/** @internal */");
        Method(code, "__equal", $"left: {name}, right: {name}", ": boolean", inner =>
        {
            inner.Line("switch (left.kind) {");
            foreach (var alternative in value.Alternatives)
            {
                var kind = Quote(Member(alternative.Label));
                inner.Line($"    case {kind}:");
                inner.Line($"        return right.kind === {kind} && {Equal(alternative, owner, "left.value", "right.value")};");
            }

            inner.Line("}");
        });
        code.Close("};");
    }

    // A method of an object literal, which ends with `},`; parameters that the body does not use start with `_`.
    private static void Method(GesSchemaPlanner.Code code, string head, string parameters, string result, Action<GesSchemaPlanner.Code> body)
    {
        var inner = new GesSchemaPlanner.Code(code.Depth + 1);
        body(inner);
        var text = inner.ToString();
        var list = new List<string>();
        foreach (var parameter in parameters.Split([", "], StringSplitOptions.None))
        {
            var name = parameter.Substring(0, parameter.IndexOfAny([':', ' ']));
            list.Add(GesTypeScriptEmitter.Reads(text, name) ? parameter : "_" + parameter);
        }

        code.Line($"{head}({string.Join(", ", list)}){result} {{");
        code.Raw(text);
        code.Line("},");
    }
}
