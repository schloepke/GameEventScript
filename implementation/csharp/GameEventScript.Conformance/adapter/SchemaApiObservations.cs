// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

// Reads schema sources and binds them, then encodes, decodes and checks documents as a case requests.
internal static class SchemaApiObservations
{
    internal static void Validate(JsonElement input)
    {
        RuntimeValues.Fields(
            input,
            "sources",
            "root",
            "parameters",
            "bind",
            "encode",
            "encodeExternal",
            "baselineExternal",
            "externalFields",
            "failingField",
            "baselineFailingField",
            "failingCode",
            "encodeBuffer",
            "baseline",
            "decode",
            "decodeLimit",
            "key",
            "complete",
            "dump",
            "dumpBaseline",
            "deltaEncode",
            "deltaDecode",
            "describe",
            "extensions",
            "externals",
            "importSets",
            "modules",
            "checkExtensions",
            "checkExternalTypes",
            "checkImportSets",
            "checkMessages",
            "format",
            "document",
            "readDocument",
            "network",
            "handle",
            "contentHash",
            "changeBase",
            "store",
            "visible",
            "leases",
            "ids");
        if (input.GetProperty("leases") is { ValueKind: JsonValueKind.Object } leases)
        {
            RuntimeValues.Fields(leases, "maxPerSession", "policy", "steps");
            foreach (var step in leases.GetProperty("steps").EnumerateArray()) RuntimeValues.Fields(step, "action", "target");
        }

        if (input.GetProperty("encode").ValueKind != JsonValueKind.Null) _ = ValueApiObservations.Construct(input.GetProperty("encode"));
        if (input.GetProperty("baseline").ValueKind != JsonValueKind.Null) _ = ValueApiObservations.Construct(input.GetProperty("baseline"));
        if (input.GetProperty("complete").ValueKind != JsonValueKind.Null) _ = ValueApiObservations.Construct(input.GetProperty("complete"));
        if (input.GetProperty("contentHash").ValueKind != JsonValueKind.Null) _ = ValueApiObservations.Construct(input.GetProperty("contentHash"));
        if (input.GetProperty("changeBase") is { ValueKind: JsonValueKind.Object } changeBase)
        {
            RuntimeValues.Fields(changeBase, "state", "path");
            _ = ValueApiObservations.Construct(changeBase.GetProperty("state"));
        }

        if (input.GetProperty("checkExtensions") is { ValueKind: JsonValueKind.Array } checks)
        {
            foreach (var check in checks.EnumerateArray())
            {
                RuntimeValues.Fields(check, "resolves", "lists", "behind", "namespaces");
                if (check.GetProperty("lists").ValueKind != JsonValueKind.Null) _ = Texts(check.GetProperty("lists")).Select(Reference).ToArray();
            }
        }

        if (input.GetProperty("checkExternalTypes") is { ValueKind: JsonValueKind.Array } types)
        {
            foreach (var check in types.EnumerateArray())
            {
                RuntimeValues.Fields(check, "registry", "lists", "unresolved", "hidden", "behind", "types");
                foreach (var definition in check.GetProperty("registry").EnumerateArray()) _ = Definition(definition);
            }
        }

        if (input.GetProperty("checkMessages") is { ValueKind: JsonValueKind.Array } messages)
        {
            foreach (var message in messages.EnumerateArray()) _ = ValueApiObservations.Construct(message);
        }

        if (input.GetProperty("ids") is { ValueKind: JsonValueKind.Object } ids)
        {
            RuntimeValues.Fields(ids, "values", "texts");
            foreach (var value in ids.GetProperty("values").EnumerateArray()) _ = ValueApiObservations.Construct(value);
        }

        if (input.GetProperty("visible") is { ValueKind: JsonValueKind.Object } visible)
        {
            RuntimeValues.Fields(visible, "store", "state", "self", "party");
            _ = ValueApiObservations.Construct(visible.GetProperty("state"));
            _ = ValueApiObservations.Construct(visible.GetProperty("self"));
            if (visible.GetProperty("party").ValueKind != JsonValueKind.Null) _ = ValueApiObservations.Construct(visible.GetProperty("party"));
        }
    }

    internal static object Run(JsonElement input)
    {
        var result = new Dictionary<string, object?>();
        try
        {
            var sources = input.GetProperty("sources").EnumerateArray().Select((text, index) => new GesSchemaSource($"schema{index}.gess", text.GetString()!)).ToArray();
            var set = GesSchemaSet.Parse(sources);
            if (input.GetProperty("extensions").GetBoolean()) result["extensions"] = set.Extensions.Select(Describe).ToArray();
            if (input.GetProperty("externals").GetBoolean()) result["externals"] = set.ExternalTypes.Select(Describe).ToArray();
            if (input.GetProperty("importSets").GetBoolean()) result["importSets"] = set.ImportSets.Select(static imports => new { module = imports.Module, name = imports.Name, imports = imports.Imports.ToArray(), open = imports.Open.ToArray() }).ToArray();
            if (input.GetProperty("modules").GetBoolean()) result["modules"] = Modules(set);
            if (input.GetProperty("checkExtensions") is { ValueKind: JsonValueKind.Array } checks) result["extensionIssues"] = checks.EnumerateArray().Select(check => CheckExtensions(set, check)).ToArray();
            if (input.GetProperty("checkExternalTypes") is { ValueKind: JsonValueKind.Array } types) result["externalIssues"] = types.EnumerateArray().Select(check => CheckExternalTypes(set, check)).ToArray();
            if (input.GetProperty("checkImportSets").GetBoolean()) result["importSetIssues"] = set.CheckImportSets().Select(Describe).ToArray();
            if (input.GetProperty("format").GetBoolean()) result["formatted"] = sources.Select(source => GesSchemaFormatter.Print(GesSchemaSourceReader.Read(source.Text))).ToArray();
            var parameters = new GesSchemaParameters();
            foreach (var parameter in input.GetProperty("parameters").EnumerateArray())
            {
                var name = parameter.GetProperty("name").GetString()!;
                if (parameter.TryGetProperty("literal", out var literal))
                {
                    parameters.With(name, literal.GetString()!);
                    continue;
                }

                var value = RuntimeValues.Decode(parameter.GetProperty("value"));
                if (value.ValueKind == GesBytecodeTypeKind.Integer) parameters.With(name, value.AsInteger(), value.ValueUnit);
                else parameters.With(name, value.AsNumber(), value.ValueUnit);
            }
            var root = input.GetProperty("root").GetString();
            if (root is not null)
            {
                var schema = set.Schema(root);
                result["canonical"] = schema.CanonicalForm;
                result["hash"] = schema.Hash.ToString("x16");
                if (input.GetProperty("describe").GetBoolean()) result["description"] = Describe(schema);
                if (input.GetProperty("checkMessages") is { ValueKind: JsonValueKind.Array } messages) result["messageIssues"] = messages.EnumerateArray().Select(message => CheckMessage(schema, message, parameters)).ToArray();
            }

            if (input.GetProperty("network").GetString() is { } networkName)
            {
                var network = set.Network(networkName).Bind(parameters);
                result["network"] = new { canonical = network.CanonicalForm, hash = network.Hash.ToString("x16") };
                if (input.GetProperty("visible") is { ValueKind: JsonValueKind.Object } visible) result["visible"] = Visible(network, visible);
            }

            if (input.GetProperty("handle").GetString() is { } handleName)
            {
                var handle = set.HandleType(handleName);
                // The owner's policy appears only when a clause changes it from rejecting conflicts and allowing overwrites.
                var observed = new Dictionary<string, object> { ["canonical"] = handle.CanonicalForm, ["hash"] = handle.Hash.ToString("x16") };
                if (handle.Conflicts == GesConflictPolicy.Keep || handle.ForbidsOverwrite)
                    observed["changes"] = new Dictionary<string, object>
                    {
                        ["conflicts"] = handle.Conflicts == GesConflictPolicy.Keep ? "keep" : "reject",
                        ["maxConflicts"] = handle.MaxConflicts,
                        ["forbidsOverwrite"] = handle.ForbidsOverwrite
                    };
                // As does what happens to a keyed type's entries when their root is removed, unless they stay.
                if (handle.IsKeyed && handle.OnRemove != GesRemovePolicy.Keep) observed["onRemove"] = handle.OnRemove == GesRemovePolicy.Cascade ? "cascade" : "restrict";
                // The hash of what `extend schema` blocks add to its state.
                if (handle.ExtensionHash != 0) observed["extensionHash"] = handle.ExtensionHash.ToString("x16");
                // And the times of a lease type in microseconds.
                if (handle.IsLease) observed["lease"] = new Dictionary<string, object> { ["idle"] = handle.IdleMicroseconds, ["grace"] = handle.GraceMicroseconds };
                result["handle"] = observed;
                if (input.GetProperty("contentHash").ValueKind != JsonValueKind.Null) result["contentHash"] = ContentHash(handle, input.GetProperty("contentHash"));
                if (input.GetProperty("changeBase") is { ValueKind: JsonValueKind.Object } changeBase) result["changeBase"] = ChangeBase(handle, changeBase);
                if (input.GetProperty("leases") is { ValueKind: JsonValueKind.Object } leases) result["leases"] = GameEventScriptConformanceLeases.Run(handle, leases);
                if (input.GetProperty("ids") is { ValueKind: JsonValueKind.Object } ids) result["ids"] = Ids(handle, ids);
            }

            if (input.GetProperty("document").GetString() is { } document) result["document"] = Check(set, document, root, parameters);
            if (input.GetProperty("readDocument") is { ValueKind: JsonValueKind.Object } reading) result["readDocument"] = ReadDocument(set, reading);
            if (input.GetProperty("store") is { ValueKind: JsonValueKind.Object } store) result["store"] = Stores(set, store);
            if (input.GetProperty("bind").GetBoolean())
            {
                var bound = set.Schema(root!).Bind(parameters);
                result["bindingHash"] = bound.BindingHash.ToString("x16");
                result["maxByteCount"] = bound.MaxByteCount;
                if (input.GetProperty("encode").ValueKind != JsonValueKind.Null) result["encoded"] = Encode(bound, input);
                if (input.GetProperty("decode").GetString() is { } decode) result["decoded"] = Decode(bound, decode, input);
                if (input.GetProperty("key").GetString() is { } key) result["key"] = GesSchemaValues.ReadKey(bound, Convert.FromHexString(key));
                if (input.GetProperty("complete").ValueKind != JsonValueKind.Null) result["completed"] = Complete(bound, input.GetProperty("complete"));
                if (input.GetProperty("deltaEncode").ValueKind != JsonValueKind.Null) result["deltaEncoded"] = DeltaEncode(bound, input.GetProperty("deltaEncode"));
                if (input.GetProperty("deltaDecode").ValueKind != JsonValueKind.Null) result["deltaDecoded"] = DeltaDecode(bound, input.GetProperty("deltaDecode"));
                if (input.GetProperty("dump").GetString() is { } dump)
                {
                    var read = input.GetProperty("dumpBaseline").GetString() is { } baseline
                        ? GesSchemaDump.Read(bound, Convert.FromHexString(dump), Convert.FromHexString(baseline))
                        : GesSchemaDump.Read(bound, Convert.FromHexString(dump));
                    result["dump"] = new { text = read.Text, valid = read.IsValid };
                }
            }
        }
        catch (GesSchemaException exception)
        {
            var error = new Dictionary<string, object?> { ["code"] = exception.Code, ["line"] = exception.Line, ["column"] = exception.Column, ["source"] = exception.SourceName };
            if (exception.Other is { } other) error["other"] = new { source = other.SourceName, line = other.Line, column = other.Column };
            var errors = exception.Diagnostics.Select(Describe).ToArray();
            return new { status = "ok", schema = new { error, errors, syntaxErrors = input.GetProperty("sources").EnumerateArray().Sum(static source => GesSchemaSourceReader.Read(source.GetString()!).Errors.Length) } };
        }

        return new { status = "ok", schema = result };
    }

    private static Dictionary<string, object?> Describe(GesDiagnostic diagnostic)
    {
        var location = diagnostic.SourceLocation;
        var entry = new Dictionary<string, object?>
        {
            ["code"] = diagnostic.Code,
            ["source"] = location?.SourceName ?? "",
            ["line"] = location?.Line ?? 0,
            ["column"] = location?.Column ?? 0,
            ["endLine"] = location?.EndLine ?? 0,
            ["endColumn"] = location?.EndColumn ?? 0
        };
        if (diagnostic.Other is { } first) entry["other"] = new { source = first.SourceName, line = first.Line, column = first.Column };
        return entry;
    }

    // The modules of the set and that of each declaration with a public description, by the name it is written with.
    private static object Modules(GesSchemaSet set)
    {
        var declared = new Dictionary<string, string>();
        foreach (var schema in set.Schemas) declared.Add(schema.Kind == GesSchemaKind.Schema ? ":" + schema.Name : schema.Name + "()", schema.Module);
        foreach (var handle in set.HandleTypes) declared.Add("@" + handle.Name, handle.Module);
        foreach (var network in set.Networks) declared.Add(":" + network.Name, network.Module);
        foreach (var extension in set.Extensions) declared.Add(":" + extension.Reference.SignatureId, extension.Module);
        foreach (var external in set.ExternalTypes) declared.Add(":" + external.Name, external.Module);
        foreach (var imports in set.ImportSets) declared.Add("imports " + imports.Name, imports.Module);
        return new { names = set.Modules.ToArray(), declarations = declared };
    }

    // The id each value gives a handle, and the value each text stands for as an id; null for one the type refuses.
    private static object Ids(GesHandleType handle, JsonElement input)
    {
        var root = handle.Root ?? handle;
        return new
        {
            values = input.GetProperty("values").EnumerateArray().Select(value => Refused(() => Id(handle.CreateHandle(ValueApiObservations.Construct(value)).Id))).ToArray(),
            texts = input.GetProperty("texts").EnumerateArray().Select(text => Refused(() =>
            {
                var id = GesHandle.Create(root.Name, GesValue.GesText(text.GetString()!));
                return RuntimeValues.Encode(handle.IdValue(handle.IsKeyed ? GesHandle.CreateKeyed(handle.Name, id) : GesHandle.Create(handle.Name, id.Id)));
            })).ToArray()
        };

        static object Id(GesValue id) => id.ValueKind == GesBytecodeTypeKind.Integer ? id.AsInteger() : id.AsText();

        static object? Refused(Func<object?> read)
        {
            try { return read(); }
            catch (ArgumentException) { return null; }
        }
    }

    // Only what differs from the default, so that expectations stay readable.
    private static Dictionary<string, object?> DescribeDefault(GesSchemaDefaultInfo fallback)
    {
        var described = new Dictionary<string, object?> { ["kind"] = fallback.Kind.ToString() };
        if (fallback.Number is { } number) described["value"] = Text(number);
        else if (fallback.Kind == GesSchemaDefaultKind.Boolean) described["value"] = fallback.Boolean;
        else if (fallback.Kind == GesSchemaDefaultKind.Text) described["value"] = fallback.Name;
        else if (fallback.Kind == GesSchemaDefaultKind.Record)
            described["entries"] = fallback.Entries.Select(entry => new Dictionary<string, object?> { ["name"] = entry.Name, ["value"] = DescribeDefault(entry.Value) }).ToArray();
        else if (fallback.Kind != GesSchemaDefaultKind.Empty) described["name"] = fallback.Name;
        return described;
    }

    private static Dictionary<string, object?> Describe(GesSchema schema)
    {
        var result = new Dictionary<string, object?> { ["name"] = schema.Name, ["kind"] = schema.Kind.ToString() };
        if (schema.WireGroup is { } wire) result["wireGroup"] = wire;
        if (schema.ModelGroup is { } model) result["modelGroup"] = model;
        if (schema.IsAbstract) result["abstract"] = true;
        if (schema.IsOpen) result["open"] = true;
        if (schema.ExtensionHash != 0) result["extensionHash"] = schema.ExtensionHash.ToString("x16");
        if (schema.PackedWidth > 0)
        {
            result["packedWidth"] = schema.PackedWidth;
            result["packedBits"] = schema.PackedBits;
        }
        if (schema.Takes.Count > 0) result["takes"] = schema.Takes.Select(take =>
        {
            var entry = new Dictionary<string, object?> { ["schema"] = take.Schema.Name };
            if (take.IsAllOptional) entry["allOptional"] = true;
            if (take.Without.Count > 0) entry["without"] = take.Without.ToArray();
            return entry;
        }).ToArray();
        if (schema.Parameters.Count > 0) result["parameters"] = schema.Parameters.Select(parameter => Unit(new Dictionary<string, object?> { ["name"] = parameter.Name, ["kind"] = parameter.Kind.ToString() }, parameter.Unit)).ToArray();
        if (schema.Fields.Count > 0) result["fields"] = schema.Fields.Select(Describe).ToArray();
        if (schema.ComputedFields.Count > 0) result["computed"] = schema.ComputedFields.Select(field =>
        {
            var entry = Unit(new Dictionary<string, object?> { ["name"] = field.Name, ["kind"] = field.Kind.ToString() }, field.Unit);
            if (field.IsInteger) entry["integer"] = true;
            if (field.IsOptional) entry["optional"] = true;
            entry["expression"] = field.Expression;
            return entry;
        }).ToArray();
        if (schema.Constants.Count > 0) result["constants"] = schema.Constants.Select(constant =>
        {
            var entry = Unit(new Dictionary<string, object?> { ["name"] = constant.Name, ["kind"] = constant.Kind.ToString() }, constant.Unit);
            if (constant.IsInteger) entry["integer"] = true;
            entry["value"] = Text(constant.Value);
            return entry;
        }).ToArray();
        if (schema.Tags.Count > 0) result["tags"] = schema.Tags.ToArray();
        if (schema.Members.Count > 0) result["members"] = schema.Members.Select(member => member.Name).ToArray();
        return result;
    }

    // A registry of the given signatures, which lists others where a case says so and none where it cannot list.
    private sealed class ScriptedRegistry(string[] resolved, GesExtensionReference[]? listed) : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IReadOnlyList<GesExtensionReference>? References => listed;

        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => resolved.Contains(reference.SignatureId) ? this : null;

        public void Invoke(GesExtensionCall call)
        {
        }
    }

    private static object CheckExtensions(GesSchemaSet set, JsonElement check)
    {
        IGesExtensionRegistry? registry = check.GetProperty("resolves") is { ValueKind: JsonValueKind.Array } resolves
            ? new ScriptedRegistry(Texts(resolves), check.GetProperty("lists") is { ValueKind: JsonValueKind.Array } lists ? Texts(lists).Select(Reference).ToArray() : null)
            : null;
        foreach (var library in Texts(check.GetProperty("behind")).Reverse()) registry = library == "host" ? GesHostLibrary.Extensions(registry) : GesGeometryLibrary.Extensions(registry);
        try
        {
            return set.CheckExtensions(registry!, Texts(check.GetProperty("namespaces")))
                .Select(issue => (issue.Kind == GesExtensionIssueKind.Missing ? "missing " : "undeclared ") + issue.Reference.SignatureId).ToArray();
        }
        catch (ArgumentException exception) when (exception is not ArgumentNullException)
        {
            return "invalidArgument";
        }
    }

    // A registry of the given definitions, which resolves none of some constructors and lists none of some types, or cannot list.
    private sealed class ScriptedTypes(GesExternalTypeDefinition[] definitions, bool lists, string[] unresolved, string[] hidden) : IGesExternalTypeRegistry
    {
        public IReadOnlyList<GesExternalTypeDefinition>? Types => lists ? definitions.Where(definition => !hidden.Contains(definition.Name)).ToArray() : null;

        public IGesExternalTypeConstructor? Resolve(GesExternalTypeConstructorReference reference)
            => unresolved.Contains(reference.SignatureId) ? null
                : definitions.SelectMany(definition => definition.Constructors).FirstOrDefault(constructor => constructor.SignatureId == reference.SignatureId) is { } found ? new ScriptedConstructor(found) : null;
    }

    private sealed class ScriptedConstructor(GesExternalTypeConstructorDefinition definition) : IGesExternalTypeConstructor
    {
        public GesExternalTypeConstructorDefinition Definition => definition;

        public void Invoke(GesExternalTypeConstructorCall call)
        {
        }
    }

    // A definition whose types are written as a registry names them, a Quantity, Point or Vector with its unit such as Point(m).
    private static GesExternalTypeDefinition Definition(JsonElement input)
    {
        RuntimeValues.Fields(input, "name", "fields", "constructors");
        var name = input.GetProperty("name").GetString()!;
        return new GesExternalTypeDefinition(name,
            input.GetProperty("fields").EnumerateObject().Select(field => Typed(field.Value.GetString()!) is var (type, kind, unit) && kind is { } given
                ? new GesExternalTypeFieldDefinition(field.Name, given, unit) : new GesExternalTypeFieldDefinition(field.Name, type)),
            input.GetProperty("constructors").EnumerateArray().Select(constructor => new GesExternalTypeConstructorDefinition(name, constructor.EnumerateObject().Select(parameter =>
                Typed(parameter.Value.GetString()!) is var (type, kind, unit) && kind is { } given ? new GesExternalTypeParameterDefinition(parameter.Name, given, unit) : new GesExternalTypeParameterDefinition(parameter.Name, type)))));

        static (string Type, GesBytecodeTypeKind? Kind, GesQuantityUnit Unit) Typed(string type)
        {
            var open = type.IndexOf('(');
            return open < 0 ? (type, null, GesQuantityUnit.UnitNone)
                : ("", type[..open] switch { "Point" => GesBytecodeTypeKind.Point, "Vector" => GesBytecodeTypeKind.Vector, _ => GesBytecodeTypeKind.Float }, GesQuantityUnits.ParseQuantityName(type[(open + 1)..^1])!.Value);
        }
    }

    private static object CheckExternalTypes(GesSchemaSet set, JsonElement check)
    {
        IGesExternalTypeRegistry registry = new ScriptedTypes(check.GetProperty("registry").EnumerateArray().Select(Definition).ToArray(), check.GetProperty("lists").GetBoolean(), Texts(check.GetProperty("unresolved")), Texts(check.GetProperty("hidden")));
        if (check.GetProperty("behind").GetBoolean()) registry = GesGeometryLibrary.ExternalTypes(registry);
        try
        {
            return set.CheckExternalTypes(registry, Texts(check.GetProperty("types")))
                .Select(issue => issue.Kind.ToString().ToLowerInvariant() + " " + (issue.Constructor?.SignatureId ?? issue.TypeName) + (issue.FieldName.Length > 0 ? "." + issue.FieldName : "")).ToArray();
        }
        catch (ArgumentException exception) when (exception is not ArgumentNullException)
        {
            return "invalidArgument";
        }
    }

    private static string[] Texts(JsonElement list) => list.EnumerateArray().Select(text => text.GetString()!).ToArray();

    // The reference of a signature such as a.b.f(x,_).
    private static GesExtensionReference Reference(string signature)
    {
        var open = signature.IndexOf('(');
        var dot = signature.LastIndexOf('.', open);
        return new GesExtensionReference(signature[..dot], signature[(dot + 1)..open], signature[(open + 1)..^1].Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    private static Dictionary<string, object?> Describe(GesSchemaFieldInfo field)
    {
        var entry = new Dictionary<string, object?> { ["name"] = field.Name, ["alternatives"] = field.Alternatives.Select(Describe).ToArray() };
        if (field.IsUnlabeled) entry["unlabeled"] = true;
        if (field.IsOptional) entry["optional"] = true;
        if (field.IsKey) entry["key"] = true;
        if (field.Block != GesSchemaBlockPart.None) entry["block"] = field.Block.ToString();
        if (field.Default is { } fallback) entry["default"] = DescribeDefault(fallback);
        if (field.AddedBy is { } block) entry["addedBy"] = new { source = block.SourceName, line = block.Line, column = block.Column };
        return entry;
    }

    private static Dictionary<string, object?> Describe(GesExtensionDeclaration extension)
    {
        var result = new Dictionary<string, object?>
        {
            ["namespace"] = extension.Namespace,
            ["name"] = extension.Name,
            ["signature"] = extension.Reference.SignatureId,
            ["result"] = extension.Result.Select(Describe).ToArray()
        };
        if (extension.IsPredicate) result["predicate"] = true;
        if (extension.IsResultOptional) result["optional"] = true;
        if (extension.Arguments.Count > 0) result["arguments"] = extension.Arguments.Select(Describe).ToArray();
        return result;
    }

    private static Dictionary<string, object?> Describe(GesExternalDeclaration external)
    {
        var result = new Dictionary<string, object?> { ["name"] = external.Name };
        if (external.Fields.Count > 0) result["fields"] = external.Fields.Select(Describe).ToArray();
        if (external.Constructors.Count > 0)
            result["constructors"] = external.Constructors.Select(constructor => new Dictionary<string, object?>
            {
                ["signature"] = constructor.Reference.SignatureId,
                ["arguments"] = constructor.Arguments.Select(Describe).ToArray()
            }).ToArray();
        return result;
    }

    private static Dictionary<string, object?> Describe(GesSchemaType type)
    {
        var result = Unit(new Dictionary<string, object?> { ["kind"] = type.Kind.ToString() }, type.Unit);
        Limits(result, type.IsInteger, type.IsWrapping, type.Lower, type.Upper, type.Step, type.Delta);
        if (type.Tags.Count > 0) result["tags"] = type.Tags.ToArray();
        if (type.Max is { } max) result["max"] = max;
        if (type.Element.Count > 0) result["element"] = type.Element.Select(Describe).ToArray();
        if (type.Depth > 0) result["depth"] = type.Depth;
        if (type.Axes.Count > 0) result["axes"] = type.Axes.Select(axis =>
        {
            var entry = new Dictionary<string, object?> { ["name"] = axis.Name };
            Limits(entry, axis.IsInteger, axis.IsWrapping, axis.Lower, axis.Upper, axis.Step, axis.Delta);
            return entry;
        }).ToArray();
        if (type.HasFreeUnit) result["freeUnit"] = true;
        if (type.ExternalType.Length > 0) result["external"] = type.ExternalType;
        if (type.Schema is { } schema) result["schema"] = schema.Name;
        if (type.Kind == GesSchemaTypeKind.Type && type.HandleType is { } handle) result["handleType"] = handle.Name;
        if (type.Within is { } within) result["within"] = within.Name;
        if (type.Bound != GesSchemaTypeBound.Any) result["bound"] = type.Bound.ToString();
        if (type.BoundType.Length > 0) result["boundType"] = type.BoundType;
        if (type.AnchorKind != GesSchemaAnchorKind.None)
        {
            result["anchorKind"] = type.AnchorKind.ToString();
            result["anchor"] = type.Anchor;
            if (type.AnchorList.Length > 0) result["anchorList"] = type.AnchorList;
        }

        if (type.Roots.Count > 0) result["roots"] = type.Roots.ToArray();
        if (type.IsRelative) result["relative"] = true;
        if (type.RelativeTo.Length > 0) result["relativeTo"] = type.RelativeTo;
        return result;
    }

    private static Dictionary<string, object?> Unit(Dictionary<string, object?> result, GesQuantityUnit unit)
    {
        if (unit != GesQuantityUnit.UnitNone) result["unit"] = unit.ToTypeName();
        return result;
    }

    private static void Limits(Dictionary<string, object?> result, bool integer, bool wrapping, GesSchemaBound? lower, GesSchemaBound? upper, GesSchemaBound? step, GesSchemaBound? delta)
    {
        if (integer) result["integer"] = true;
        if (wrapping) result["wrapping"] = true;
        if (lower is { } first) result["lower"] = Text(first);
        if (upper is { } last) result["upper"] = Text(last);
        if (step is { } size) result["step"] = Text(size);
        if (delta is { } range) result["delta"] = Text(range);
    }

    private static string Text(GesSchemaBound bound) => bound.IsParameter ? "parameter " + bound.Parameter : $"{bound.Significand}e{bound.Exponent}";

    private static object Check(GesSchemaSet set, string document, string? root, GesSchemaParameters parameters)
    {
        try
        {
            if (root is null) set.CheckDocument(document, parameters);
            else set.Schema(root).CheckDocument(document, parameters);
            return new { ok = true };
        }
        catch (GesSchemaException exception)
        {
            var validation = root is null ? set.ValidateDocument(document, parameters) : set.Schema(root).ValidateDocument(document, parameters);
            return new { error = new { code = exception.Code, line = exception.Line, column = exception.Column }, errors = DocumentApiObservations.Errors(validation) };
        }
    }

    // Reads a document as generated models do: the header names an expected schema, and the entries are checked against it.
    // A printed document also reports its text, printed as a generated model prints it, and what reading that text gives.
    private static object ReadDocument(GesSchemaSet set, JsonElement input)
    {
        RuntimeValues.Fields(input, "text", "expected", "print");
        var expected = input.GetProperty("expected").EnumerateArray().Select(name => name.GetString()!).ToArray();
        try
        {
            var document = GesSchemaDocument.Read(set, input.GetProperty("text").GetString()!, expected);
            if (input.GetProperty("print").ValueKind == JsonValueKind.Null) return new { schema = document.Schema, value = RuntimeValues.Encode(document.Value) };
            var printed = GesSchemaDocument.Print(set, document.Value, DocumentApiObservations.Format(input.GetProperty("print")));
            return new { schema = document.Schema, value = RuntimeValues.Encode(document.Value), printed, reread = ReadDocument(set, printed, expected) };
        }
        catch (GesDocumentException exception)
        {
            return new { error = new { code = exception.Code, line = exception.Line, column = exception.Column, path = exception.Path } };
        }
    }

    private static object ReadDocument(GesSchemaSet set, string text, string[] expected)
    {
        try
        {
            var document = GesSchemaDocument.Read(set, text, expected);
            return new { schema = document.Schema, value = RuntimeValues.Encode(document.Value) };
        }
        catch (GesDocumentException exception)
        {
            return new { error = new { code = exception.Code, line = exception.Line, column = exception.Column, path = exception.Path } };
        }
    }

    // Reads the stores in order, each with every earlier one as a dependency, from named roots or from sources: the entries
    // of every type the last read names, with the sources of its last type, the errors of the first that fails, or the code
    // of a source failure. A printed input adds the document of the last read, or of the stores created from entries.
    private static object Stores(GesSchemaSet set, JsonElement input)
    {
        RuntimeValues.Fields(input, "files", "stores", "latest", "index", "print", "create", "format", "state", "limits");
        List<IReadOnlyList<GesStore>> read;
        try
        {
            read = ReadGroups(set, input);
        }
        catch (GesStoreException exception)
        {
            return new { errors = exception.Diagnostics.Select(StoreError).ToArray() };
        }
        catch (GesHandleException exception)
        {
            return new { failure = exception.Code };
        }

        // A state document read alone against every store read.
        if (input.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Object)
        {
            try
            {
                var value = GesStore.ReadState(set.HandleType(state.GetProperty("type").GetString()!), state.GetProperty("text").GetString()!, read.SelectMany(group => group).ToArray(), DocumentLimits(input.GetProperty("limits")));
                return new { state = RuntimeValues.Encode(value) };
            }
            catch (GesStoreException exception)
            {
                return new { errors = exception.Diagnostics.Select(StoreError).ToArray() };
            }
        }

        var last = read.Count > 0 ? read[^1] : [];
        var result = new Dictionary<string, object?>
        {
            ["entries"] = last.SelectMany(store => store.Entries).Select(entry => new
            {
                id = entry.Id,
                handle = entry.Handle.ToString(),
                origin = Location(entry.Origin),
                value = RuntimeValues.Encode(entry.Value)
            }).ToArray(),
            ["sources"] = last.Count > 0 ? last[^1].Sources.Select(source => source.ToString()).ToArray() : [],
            ["indexes"] = last.Count > 0 ? Indexes(last[^1], input) : new Dictionary<string, string[]>()
        };
        var format = input.GetProperty("format").ValueKind == JsonValueKind.Null ? null : DocumentApiObservations.Format(input.GetProperty("format"));
        if (input.GetProperty("print").GetBoolean()) result["printed"] = GesStore.Print(last, format);
        if (input.GetProperty("create").ValueKind == JsonValueKind.Array)
        {
            try
            {
                var created = input.GetProperty("create").EnumerateArray().Select(store => GesStore.Create(set.HandleType(store.GetProperty("type").GetString()!),
                    store.GetProperty("entries").EnumerateArray().Select(entry => (GesHandle.Parse(entry.GetProperty("handle").GetString()!), ValueApiObservations.Construct(entry.GetProperty("state")))).ToArray())).ToArray();
                result["printed"] = GesStore.Print(created, format);
            }
            catch (ArgumentException)
            {
                result["printFailure"] = "invalidArgument";
            }
        }

        return result;
    }

    // Reads the stores of a store input in order, each with every earlier one as a dependency; the first failure throws.
    internal static List<GesStore> ReadStores(GesSchemaSet set, JsonElement input) => ReadGroups(set, input).SelectMany(group => group).ToList();

    // The limits of store documents, or null where the request leaves them out; an absent member is that of every document.
    internal static GesDocumentLimits? DocumentLimits(JsonElement limits)
    {
        if (limits.ValueKind == JsonValueKind.Null) return null;
        RuntimeValues.Fields(limits, "scalars", "items");
        var (scalars, items) = (limits.GetProperty("scalars"), limits.GetProperty("items"));
        return new GesDocumentLimits
        {
            MaxInputScalars = scalars.ValueKind == JsonValueKind.Null ? GesDocumentLimits.Default.MaxInputScalars : scalars.GetInt32(),
            MaxItems = items.ValueKind == JsonValueKind.Null ? GesDocumentLimits.Default.MaxItems : items.GetInt32(),
        };
    }

    // Reads the stores of a store input in order, each read with one or several types; the first failure throws.
    private static List<IReadOnlyList<GesStore>> ReadGroups(GesSchemaSet set, JsonElement input)
    {
        var table = input.GetProperty("files").EnumerateArray()
            .Select(file => new StoreFile(file.GetProperty("root").GetString()!, file.GetProperty("path").GetString()!, file.GetProperty("text").GetString()!,
                file.GetProperty("version").ValueKind == JsonValueKind.Null ? null : file.GetProperty("version").GetInt64())).ToArray();
        var limits = DocumentLimits(input.GetProperty("limits"));
        var files = new StoreFiles(table);
        var source = new StoreSource(table, input.GetProperty("latest").ValueKind == JsonValueKind.Null ? null : input.GetProperty("latest").GetInt64());
        var read = new List<IReadOnlyList<GesStore>>();
        var known = new List<GesStore>();
        foreach (var store in input.GetProperty("stores").EnumerateArray())
        {
            var types = store.GetProperty("types").EnumerateArray().Select(type => set.HandleType(type.GetString()!)).ToArray();
            IReadOnlyList<GesStore> group;
            if (store.GetProperty("sources").ValueKind == JsonValueKind.Array)
            {
                var roots = store.GetProperty("sources").EnumerateArray()
                    .Select(root => new GesStoreSourceRoot(GesHandle.Parse(root.GetProperty("handle").GetString()!), root.GetProperty("path").GetString()!)).ToArray();
                group = GesStore.Read(types, roots, source, known.ToArray(), limits);
            }
            else
            {
                var roots = store.GetProperty("roots").EnumerateArray()
                    .Select(root => new GesStoreRoot(root.GetProperty("name").GetString()!, root.GetProperty("path").GetString()!)).ToArray();
                group = GesStore.Read(types, roots, files, known.ToArray(), limits);
            }

            read.Add(group);
            known.AddRange(group);
        }

        return read;
    }

    // The handles of the last store through each requested projection, by projection name.
    private static Dictionary<string, string[]> Indexes(GesStore store, JsonElement input)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!input.TryGetProperty("index", out var names)) return result;
        foreach (var name in names.EnumerateArray())
        {
            var projection = store.Type.Projections.FirstOrDefault(candidate => candidate.Name == name.GetString())
                ?? throw new ArgumentException($"':{name.GetString()}' is no projection of '@{store.Type.Name}'.");
            result[projection.Name] = store.Index(projection).Select(handle => handle.ToString()).ToArray();
        }

        return result;
    }

    private static Dictionary<string, object?> StoreError(GesStoreDiagnostic diagnostic)
    {
        var error = new Dictionary<string, object?> { ["code"] = diagnostic.Code, ["location"] = Location(diagnostic.Location) };
        if (diagnostic.FieldPath.Length > 0) error["fieldPath"] = diagnostic.FieldPath;
        if (diagnostic.Other is { } other) error["other"] = Location(other);
        if (diagnostic.Suggestion is { } suggestion) error["suggestion"] = suggestion;
        return error;
    }

    private static Dictionary<string, object?> Location(GesSourceLocation location)
    {
        var result = new Dictionary<string, object?> { ["root"] = location.ModuleName, ["path"] = location.SourceName };
        if (location.Line is { } line) result["line"] = line;
        if (location.Column is { } column) result["column"] = column;
        return result;
    }

    private sealed record StoreFile(string Root, string Path, string Text, long? Version);

    private sealed class StoreFiles(StoreFile[] files) : IGesStoreFiles
    {
        public string? Read(string root, string path) => Find(files, root, path)?.Text;

        internal static StoreFile? Find(StoreFile[] files, string root, string path)
        {
            foreach (var file in files)
                if (file.Root == root && file.Path == path) return file;
            return null;
        }
    }

    // Answers a root file from the table: its root is the root handle's id. A present file answers with its own version,
    // else the root handle's, else the latest.
    private sealed class StoreSource(StoreFile[] files, long? latest) : IGesStoreSource
    {
        public GesStoreFile Read(GesHandle root, string path)
        {
            var name = root.Id.ValueKind == GesBytecodeTypeKind.Text ? root.Id.AsText() : root.Id.AsInteger().ToString(CultureInfo.InvariantCulture);
            if (StoreFiles.Find(files, name, path) is not { } file) return GesStoreFile.Missing;
            if (file.Version is { } own) return new GesStoreFile(file.Text, GesValue.GesInteger(own));
            if (root.HasVersion) return new GesStoreFile(file.Text, root.Version);
            return latest is { } number ? new GesStoreFile(file.Text, GesValue.GesInteger(number)) : new GesStoreFile(file.Text);
        }
    }

    private static object Encode(GesBoundSchema bound, JsonElement input)
    {
        var size = input.GetProperty("encodeBuffer").ValueKind == JsonValueKind.Null ? (int)bound.MaxByteCount : input.GetProperty("encodeBuffer").GetInt32();
        var buffer = new byte[size];
        try
        {
            var value = ValueApiObservations.Construct(input.GetProperty("encode"));
            var externalFields = input.GetProperty("externalFields").EnumerateArray().Select(name => name.GetString()!).ToArray();
            if (externalFields.Length > 0)
            {
                value = GesValue.GesRecord(value.CustomTypeName!, value.AsMap()!.Select(entry => (entry.Key, externalFields.Contains(entry.Key) ? GesValue.GesExternal(new ValueApiObservations.ExternalRecord(entry.Value)) : entry.Value)).ToArray());
            }

            if (input.GetProperty("encodeExternal").GetBoolean()) value = GesValue.GesExternal(new ValueApiObservations.ExternalRecord(value, input.GetProperty("failingField").GetString(), input.GetProperty("failingCode").GetString()));
            var length = input.GetProperty("baseline").ValueKind == JsonValueKind.Null
                ? GesSchemaValues.Encode(bound, value, buffer)
                : GesSchemaValues.Encode(bound, value, Baseline(input), buffer);
            return new { bytes = Convert.ToHexString(buffer, 0, length).ToLowerInvariant() };
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
        catch (GesFatalRuntimeException exception)
        {
            return new { failure = exception.Diagnostic.Code };
        }
    }

    private static GesValue Baseline(JsonElement input)
    {
        var baseline = ValueApiObservations.Construct(input.GetProperty("baseline"));
        return input.GetProperty("baselineExternal").GetBoolean()
            ? GesValue.GesExternal(new ValueApiObservations.ExternalRecord(baseline, input.GetProperty("baselineFailingField").GetString(), input.GetProperty("failingCode").GetString()))
            : baseline;
    }

    private static object DeltaEncode(GesBoundSchema bound, JsonElement input)
    {
        var buffer = new byte[bound.MaxByteCount];
        try
        {
            var length = GesSchemaDelta.Encode(bound, Convert.FromHexString(input.GetProperty("record").GetString()!), Convert.FromHexString(input.GetProperty("baseline").GetString()!), buffer);
            return new { bytes = Convert.ToHexString(buffer, 0, length).ToLowerInvariant() };
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
    }

    private static object DeltaDecode(GesBoundSchema bound, JsonElement input)
    {
        var buffer = new byte[bound.MaxByteCount];
        try
        {
            var decoded = GesSchemaDelta.Decode(bound, Convert.FromHexString(input.GetProperty("delta").GetString()!), Convert.FromHexString(input.GetProperty("baseline").GetString()!), buffer);
            return new { record = Convert.ToHexString(buffer, 0, decoded.ByteCount).ToLowerInvariant(), deltaByteCount = decoded.DeltaByteCount };
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
    }

    // Whether the owner of a store shows an entry with the given state and handle to a party with the given values.
    private static bool Visible(GesBoundNetwork network, JsonElement input)
    {
        var store = network.FindStore(input.GetProperty("store").GetString()!) ?? throw new InvalidOperationException("The network has no such store.");
        var party = input.GetProperty("party").ValueKind == JsonValueKind.Null ? default : ValueApiObservations.Construct(input.GetProperty("party"));
        var handle = ValueApiObservations.Construct(input.GetProperty("self")).Handle ?? throw new InvalidOperationException("self is a handle.");
        return GesSchemaValues.IsVisible(store, ValueApiObservations.Construct(input.GetProperty("state")), handle, party);
    }

    // A base in its text form: absent, bytes: and the hex digits, hash: and 16 hex digits, none, or invalidArgument.
    private static string ChangeBase(GesHandleType handle, JsonElement input)
    {
        try
        {
            var path = input.GetProperty("path").GetString();
            var @base = GesChangeBase.Of(handle, ValueApiObservations.Construct(input.GetProperty("state")), path);
            return @base?.Kind switch
            {
                null => "none",
                GesChangeBaseKind.Absent => "absent",
                GesChangeBaseKind.Bytes => "bytes:" + Convert.ToHexString(@base.Bytes).ToLowerInvariant(),
                _ => "hash:" + @base.Hash.ToString("x16")
            };
        }
        catch (ArgumentException)
        {
            return "invalidArgument";
        }
    }

    private static object ContentHash(GesHandleType handle, JsonElement input)
    {
        try
        {
            return GesSchemaValues.ContentHash(handle, ValueApiObservations.Construct(input)).ToString();
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
    }

    // The issues of a message as it was sent, without their details, whose wording is no portable result.
    private static object CheckMessage(GesSchema schema, JsonElement input, GesSchemaParameters parameters)
    {
        var message = ValueApiObservations.Construct(input).Message ?? throw new InvalidOperationException("checkMessages requires messages");
        return GesSchemaValues.CheckMessage(schema, message, parameters).Select(issue => new { code = issue.Code, place = issue.Place, path = issue.Path }).ToArray();
    }

    // The lenient read of a message, then the strict encoding of the completed message.
    private static object Complete(GesBoundSchema bound, JsonElement input)
    {
        try
        {
            var message = ValueApiObservations.Construct(input).Message ?? throw new InvalidOperationException("complete requires a message");
            var completed = GesSchemaValues.CompleteMessage(bound, message);
            var buffer = new byte[bound.MaxByteCount];
            var length = GesSchemaValues.Encode(bound, GesValue.GesMessage(completed), buffer);
            return new { value = RuntimeValues.Encode(GesValue.GesMessage(completed)), bytes = Convert.ToHexString(buffer, 0, length).ToLowerInvariant() };
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
    }

    private static object Decode(GesBoundSchema bound, string hex, JsonElement input)
    {
        var limit = input.GetProperty("decodeLimit").ValueKind == JsonValueKind.Null ? long.MaxValue : input.GetProperty("decodeLimit").GetInt64();
        try
        {
            var decoded = input.GetProperty("baseline").ValueKind == JsonValueKind.Null
                ? GesSchemaValues.Decode(bound, Convert.FromHexString(hex), limit)
                : GesSchemaValues.Decode(bound, Convert.FromHexString(hex), Baseline(input), limit);
            return new { value = RuntimeValues.Encode(decoded.Value), byteCount = decoded.ByteCount };
        }
        catch (GesWireException exception)
        {
            return new { error = new { code = exception.Code, path = exception.Path } };
        }
        catch (GesFatalRuntimeException exception)
        {
            return new { failure = exception.Diagnostic.Code };
        }
    }
}
